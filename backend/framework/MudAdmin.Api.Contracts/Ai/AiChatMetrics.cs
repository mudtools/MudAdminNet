using System.Diagnostics.Metrics;

using MudAdmin.SharedKernel.Diagnostics;

namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// AI 对话运行时指标（docs/需求说明-05-AI.md）：记忆召回耗时/结果与流式首 token 时延。
/// Meter 与平台业务挂载点一致（<c>MudAdmin</c>），由 <c>AddMudAdminObservability</c> 统一订阅；
/// 标签仅含闭合结果集与模型键，不携带会话/智能体/用户输入等高基数值。
/// </summary>
public static class AiChatMetrics
{
    /// <summary>平台业务 Meter 名</summary>
    public const string MeterName = TelemetryNames.PlatformMeter;

    private static readonly Meter Meter = new(MeterName);

    /// <summary>记忆召回耗时（毫秒，标签 result=hit/miss/failed）</summary>
    public static readonly Histogram<double> MemoryRecallDuration =
        Meter.CreateHistogram<double>("ai.memory.recall", "ms", "记忆召回耗时");

    /// <summary>流式首 token 耗时（毫秒，标签 model / degraded）</summary>
    public static readonly Histogram<double> FirstTokenDuration =
        Meter.CreateHistogram<double>("ai.chat.first_token", "ms", "对话首 token 耗时");

    /// <summary>记录一次记忆召回（result：hit 有命中 / miss 无命中 / failed 异常降级）</summary>
    public static void OnMemoryRecall(double elapsedMs, string result)
        => MemoryRecallDuration.Record(elapsedMs, new KeyValuePair<string, object?>("result", result));

    /// <summary>记录一次流式首 token（model 为实际产出模型键，degraded 标识是否发生降级）</summary>
    public static void OnFirstToken(double elapsedMs, string? modelKey, bool degraded)
        => FirstTokenDuration.Record(elapsedMs,
            new KeyValuePair<string, object?>("model", string.IsNullOrWhiteSpace(modelKey) ? "unknown" : modelKey),
            new KeyValuePair<string, object?>("degraded", degraded ? "true" : "false"));
}
