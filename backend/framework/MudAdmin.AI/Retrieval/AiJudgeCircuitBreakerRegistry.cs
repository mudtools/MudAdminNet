namespace MudAdmin.AI.Retrieval;

/// <summary>
/// 判官熔断注册表（进程内单例）：按模型唯一键隔离连续失败与熔断开启时间，
/// 容量有界且淘汰最久未更新的键，避免 Scoped 判官实例每次重建导致熔断失效。
/// </summary>
public sealed class AiJudgeCircuitBreakerRegistry(TimeProvider? timeProvider = null)
{
    /// <summary>最多同时追踪的模型键数（超出按最久未更新淘汰）。</summary>
    public const int MaxTrackedKeys = 64;

    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private long _sequence;

    /// <summary>当前追踪的模型键数量（供监控与测试观测）。</summary>
    public int TrackedKeyCount
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    public bool IsOpen(string modelKey, int recoverySeconds)
    {
        if (string.IsNullOrWhiteSpace(modelKey))
        {
            return false;
        }

        lock (_gate)
        {
            if (!_entries.TryGetValue(modelKey, out var entry) || entry.OpenedAtTimestamp == 0)
            {
                return false;
            }

            var windowSeconds = Math.Clamp(recoverySeconds, 1, 3_600);
            if (_timeProvider.GetElapsedTime(entry.OpenedAtTimestamp).TotalSeconds >= windowSeconds)
            {
                return false;
            }

            Touch(entry);
            return true;
        }
    }

    public void RecordFailure(string modelKey, int failureThreshold)
    {
        if (string.IsNullOrWhiteSpace(modelKey))
        {
            return;
        }

        lock (_gate)
        {
            if (!_entries.TryGetValue(modelKey, out var entry))
            {
                if (_entries.Count >= MaxTrackedKeys)
                {
                    EvictOldest();
                }

                entry = new Entry();
                _entries.Add(modelKey, entry);
            }

            entry.ConsecutiveFailures++;
            Touch(entry);
            if (entry.ConsecutiveFailures >= Math.Clamp(failureThreshold, 1, 100))
            {
                entry.OpenedAtTimestamp = _timeProvider.GetTimestamp();
            }
        }
    }

    public void RecordSuccess(string modelKey)
    {
        if (string.IsNullOrWhiteSpace(modelKey))
        {
            return;
        }

        lock (_gate)
        {
            if (!_entries.TryGetValue(modelKey, out var entry))
            {
                if (_entries.Count >= MaxTrackedKeys)
                {
                    EvictOldest();
                }

                entry = new Entry();
                _entries.Add(modelKey, entry);
            }

            entry.ConsecutiveFailures = 0;
            entry.OpenedAtTimestamp = 0;
            Touch(entry);
        }
    }

    private void Touch(Entry entry)
        => entry.LastUpdatedSequence = ++_sequence;

    private void EvictOldest()
    {
        string? oldestKey = null;
        long oldestSequence = long.MaxValue;
        foreach (var pair in _entries)
        {
            if (pair.Value.LastUpdatedSequence < oldestSequence)
            {
                oldestSequence = pair.Value.LastUpdatedSequence;
                oldestKey = pair.Key;
            }
        }

        if (oldestKey is not null)
        {
            _entries.Remove(oldestKey);
        }
    }

    private sealed class Entry
    {
        public int ConsecutiveFailures { get; set; }

        public long OpenedAtTimestamp { get; set; }

        public long LastUpdatedSequence { get; set; }
    }
}
