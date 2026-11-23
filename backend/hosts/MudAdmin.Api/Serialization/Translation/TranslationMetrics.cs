using System.Diagnostics.Metrics;

using MudAdmin.Infrastructure.Observability;

namespace MudAdmin.Api.Serialization.Translation;

/// <summary>
/// 翻译回填指标（挂到 Infrastructure 已全量订阅的 <c>MudAdmin</c> Meter）：
/// <c>translation.batch</c> 按类型键统计组数与失败数，<c>translation.batch.duration</c> 记录单组耗时。
/// </summary>
public static class TranslationMetrics
{
    private static readonly Meter Meter = new(ObservabilityExtensions.MeterName);

    private static readonly Counter<long> Batch = Meter.CreateCounter<long>(
        "translation.batch", description: "翻译批量回填的组数与结果（tags: type/outcome）");

    private static readonly Histogram<double> BatchDuration = Meter.CreateHistogram<double>(
        "translation.batch.duration", unit: "ms", description: "翻译批量回填单组耗时（tags: type）");

    /// <summary>记录一次批量回填（outcome：ok / error / canceled）</summary>
    public static void Record(string typeKey, string outcome, TimeSpan elapsed)
    {
        Batch.Add(1, new KeyValuePair<string, object?>("type", typeKey),
            new KeyValuePair<string, object?>("outcome", outcome));
        BatchDuration.Record(elapsed.TotalMilliseconds, new KeyValuePair<string, object?>("type", typeKey));
    }
}
