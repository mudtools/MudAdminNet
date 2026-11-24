using MudAdmin.Application.System.Ports;

namespace MudAdmin.Api.Serialization.SensitiveTerms;

/// <summary>
/// 规则快照缓存：单例 + 5 秒 TTL，经 <see cref="IServiceScopeFactory"/> 使用作用域读端口；
/// 刷新失败保留旧快照（无旧快照时按空集合运行，不阻断业务）。
/// 管理端写入后调用 <see cref="Invalidate"/>，本实例立即生效，集群其它实例最多 5 秒延迟。
/// </summary>
public sealed partial class SensitiveTermRuleCache(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<SensitiveTermRuleCache> logger) : ISensitiveTermRuleSetProvider, IDisposable
{
    private static readonly TimeSpan Ttl = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan FailureBackoff = TimeSpan.FromSeconds(1);

    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly object _stateLock = new();
    private volatile SensitiveTermRuleSet? _snapshot;
    private long _expiresAtUtcTicks = long.MinValue;
    private long _generation;

    public async ValueTask<SensitiveTermRuleSet> GetAsync(CancellationToken ct = default)
    {
        var snapshot = _snapshot;
        if (snapshot is not null && timeProvider.GetUtcNow().UtcTicks < Volatile.Read(ref _expiresAtUtcTicks))
        {
            return snapshot;
        }

        await _refreshGate.WaitAsync(ct);
        try
        {
            snapshot = _snapshot;
            var now = timeProvider.GetUtcNow();
            if (snapshot is not null && now.UtcTicks < Volatile.Read(ref _expiresAtUtcTicks))
            {
                return snapshot;
            }

            while (true)
            {
                var generation = Volatile.Read(ref _generation);
                try
                {
                    using var scope = scopeFactory.CreateScope();
                    var reader = scope.ServiceProvider.GetRequiredService<ISensitiveTermRuleReader>();
                    var rows = await reader.ListAllAsync(ct);
                    var built = SensitiveTermRuleSet.FromSnapshots(rows);
                    var completedAt = timeProvider.GetUtcNow();

                    lock (_stateLock)
                    {
                        if (generation != _generation)
                        {
                            continue;
                        }

                        _snapshot = built;
                        Volatile.Write(ref _expiresAtUtcTicks, completedAt.Add(Ttl).UtcTicks);
                        return built;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Log.RefreshFailed(logger, ex);
                    var failedAt = timeProvider.GetUtcNow();
                    lock (_stateLock)
                    {
                        if (generation != _generation)
                        {
                            continue;
                        }

                        _snapshot ??= SensitiveTermRuleSet.Empty;
                        Volatile.Write(ref _expiresAtUtcTicks, failedAt.Add(FailureBackoff).UtcTicks);
                        return _snapshot;
                    }
                }
            }
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    /// <summary>立即使本实例快照过期（管理端写入后调用）。</summary>
    public void Invalidate()
    {
        lock (_stateLock)
        {
            _generation++;
            Volatile.Write(ref _expiresAtUtcTicks, long.MinValue);
        }
    }

    public void Dispose() => _refreshGate.Dispose();

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "敏感词规则快照刷新失败，继续使用旧快照")]
        public static partial void RefreshFailed(ILogger logger, Exception exception);
    }
}
