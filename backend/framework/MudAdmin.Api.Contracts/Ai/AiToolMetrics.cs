using System.Diagnostics.Metrics;

namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// AI 工具运行时指标（docs/PRD/PRD-AI文档工具能力完善-v1.0.md §4.1.4）。
/// <para>
/// Meter 名与平台业务挂载点一致（<c>MudAdmin</c>），由 <c>AddMudAdminObservability</c> 统一订阅，
/// 不额外引入 exporter 依赖；维度只到工具名与结果级别，避免指标基数爆炸。
/// </para>
/// </summary>
public static class AiToolMetrics
{
    /// <summary>平台业务 Meter 名（与 ObservabilityExtensions.MeterName 一致）</summary>
    public const string MeterName = "MudAdmin";

    private static readonly Meter Meter = new(MeterName);

    /// <summary>工具调用次数（标签 tool / result）</summary>
    public static readonly Counter<long> CallCount =
        Meter.CreateCounter<long>("ai.tool.call", "{time}", "AI 工具调用次数");

    /// <summary>工具调用耗时（毫秒，标签 tool）</summary>
    public static readonly Histogram<double> Duration =
        Meter.CreateHistogram<double>("ai.tool.duration", "ms", "AI 工具调用耗时");

    /// <summary>工具返回字符数（标签 tool）</summary>
    public static readonly Histogram<long> ResultChars =
        Meter.CreateHistogram<long>("ai.tool.chars", "{char}", "AI 工具返回字符数");
}
