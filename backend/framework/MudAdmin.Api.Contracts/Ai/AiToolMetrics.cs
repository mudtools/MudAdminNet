using System.Diagnostics.Metrics;

using MudAdmin.SharedKernel.Diagnostics;

namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// AI 工具运行时指标（docs/需求说明-05-AI.md）。
/// <para>
/// Meter 名与平台业务挂载点一致（<c>MudAdmin</c>），由 <c>AddMudAdminObservability</c> 统一订阅，
/// 不额外引入 exporter 依赖；维度只到工具名与结果级别，避免指标基数爆炸。
/// </para>
/// </summary>
public static class AiToolMetrics
{
    /// <summary>平台业务 Meter 名</summary>
    public const string MeterName = TelemetryNames.PlatformMeter;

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

    /// <summary>写动作工具尝试次数（标签 tool / pending_before / result）</summary>
    public static readonly Counter<long> WriteAttempt =
        Meter.CreateCounter<long>("ai.tool.write_attempt", "{time}", "AI 写动作工具尝试次数");

    /// <summary>动态工具检索命中并挂载次数（标签 tool）</summary>
    public static readonly Counter<long> DynamicMount =
        Meter.CreateCounter<long>("ai.tool.dynamic.mount", "{time}", "AI 动态工具挂载次数");
}
