using System.Diagnostics.Metrics;

using MudAdmin.Api.Contracts.AI;

namespace MudAdmin.UnitTests.AI.Chat;

/// <summary>
/// AI 对话指标记录器：订阅平台 Meter，只统计本测试进程内新产生的样本。
/// 并行测试下用锁保护结果集合；标签仅读取闭合结果集。
/// </summary>
internal sealed class AiChatMetricsRecorder : IDisposable
{
    private readonly MeterListener _listener = new();
    private readonly object _gate = new();

    public List<(string Result, double ElapsedMs)> Recalls { get; } = [];

    public List<(string ModelKey, bool Degraded, double ElapsedMs)> FirstTokens { get; } = [];

    public List<(string Result, string Mode, long Value)> CitationAudits { get; } = [];

    public AiChatMetricsRecorder()
    {
        // 触发静态初始化，保证 Start 之前仪器已发布
        _ = AiChatMetrics.MemoryRecallDuration;
        _ = AiChatMetrics.FirstTokenDuration;
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == AiChatMetrics.MeterName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
        {
            var pairs = tags.ToArray();
            lock (_gate)
            {
                if (instrument.Name == "ai.memory.recall")
                {
                    Recalls.Add((Tag(pairs, "result") ?? string.Empty, value));
                }
                else if (instrument.Name == "ai.chat.first_token")
                {
                    FirstTokens.Add((Tag(pairs, "model") ?? "unknown",
                        IsTrue(Tag(pairs, "degraded")), value));
                }
            }
        });
        _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) =>
        {
            var pairs = tags.ToArray();
            lock (_gate)
            {
                if (instrument.Name is "ai.citation.audit" or "ai.citation.audit.coverage")
                {
                    CitationAudits.Add((Tag(pairs, "result") ?? string.Empty,
                        Tag(pairs, "mode") ?? string.Empty, value));
                }
            }
        });
        _listener.Start();
    }

    public void Dispose() => _listener.Dispose();

    private static string? Tag(IEnumerable<KeyValuePair<string, object?>> tags, string key)
    {
        foreach (var tag in tags)
        {
            if (string.Equals(tag.Key, key, StringComparison.Ordinal))
            {
                return tag.Value?.ToString();
            }
        }

        return null;
    }

    private static bool IsTrue(string? value)
        => string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
}
