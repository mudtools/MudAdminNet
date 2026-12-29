using System.Diagnostics.Metrics;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.SharedKernel.Diagnostics;

namespace MudAdmin.Modules.AiKnowledge.Tests.Testing;

/// <summary>
/// 知识库指标记录器：订阅 <c>MudAdmin.AIKnowledge</c> Meter，按仪器名 + 标签集合保存样本，
/// 供索引/向量同步测试断言成功、失败、重试与死信分支。并行测试下用锁保护结果集合。
/// </summary>
internal sealed class AiKnowledgeMetricsRecorder : IDisposable
{
    private readonly MeterListener _listener = new();
    private readonly object _gate = new();

    public List<(string Instrument, string Tags, long Value)> Counters { get; } = [];

    public List<(string Instrument, string Tags, double Value)> Histograms { get; } = [];

    public AiKnowledgeMetricsRecorder()
    {
        // 触发静态初始化，保证 Start 之前仪器已发布
        _ = AiKnowledgeMetrics.IndexingDuration;
        _ = AiKnowledgeMetrics.IndexingFailedCount;
        _ = AiKnowledgeMetrics.IndexingRetryCount;
        _ = AiKnowledgeMetrics.TokenizerFallbackCount;
        _ = AiKnowledgeMetrics.EmbeddingWindowShrinkCount;
        _ = AiKnowledgeMetrics.EmbeddingDegradedBlocksCount;
        _ = AiKnowledgeMetrics.ChunkingFallbackCount;
        _ = AiKnowledgeMetrics.VectorSyncDuration;
        _ = AiKnowledgeMetrics.VectorSyncFailedCount;
        _ = AiKnowledgeMetrics.VectorSyncRetryCount;
        _ = AiKnowledgeMetrics.VectorSyncDeadLetterCount;
        // 编译/导航/图谱指标自契约层迁入平台 Meter，需与知识 Meter 一并订阅
        _ = AiRagMetrics.CompileDuration;
        _ = AiRagMetrics.NavigateCallCount;
        _ = AiRagMetrics.GraphExploreCallCount;
        _ = AiRagMetrics.JudgeResultCount;
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name is AiKnowledgeMetrics.MeterName or TelemetryNames.PlatformMeter)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _listener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
        {
            lock (_gate)
            {
                Counters.Add((instrument.Name, FormatTags(tags), measurement));
            }
        });
        _listener.SetMeasurementEventCallback<double>((instrument, measurement, tags, _) =>
        {
            lock (_gate)
            {
                Histograms.Add((instrument.Name, FormatTags(tags), measurement));
            }
        });
        _listener.Start();
    }

    public void Dispose() => _listener.Dispose();

    private static string FormatTags(ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var tag in tags)
        {
            if (builder.Length > 0)
            {
                builder.Append(',');
            }

            builder.Append(tag.Key).Append('=').Append(tag.Value);
        }

        return builder.ToString();
    }
}
