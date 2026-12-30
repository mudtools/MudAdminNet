using System.Diagnostics.Metrics;

using MudAdmin.SharedKernel.Diagnostics;

namespace MudAdmin.Api.Contracts.AI;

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

    /// <summary>模型调用耗时（毫秒，标签 model / success）</summary>
    public static readonly Histogram<double> ModelCallDuration =
        Meter.CreateHistogram<double>("ai.chat.model_call", "ms", "AI 模型调用耗时");

    /// <summary>记录一次模型调用（success=false 表示失败并进入降级判定）。</summary>
    public static void OnModelCall(double elapsedMs, string? modelKey, bool success)
        => ModelCallDuration.Record(elapsedMs,
            new KeyValuePair<string, object?>("model", string.IsNullOrWhiteSpace(modelKey) ? "unknown" : modelKey),
            new KeyValuePair<string, object?>("success", success ? "true" : "false"));

    /// <summary>记录一次记忆召回（result：hit 有命中 / miss 无命中 / failed 异常降级）</summary>
    public static void OnMemoryRecall(double elapsedMs, string result)
        => MemoryRecallDuration.Record(elapsedMs, new KeyValuePair<string, object?>("result", result));

    /// <summary>记录一次流式首 token（model 为实际产出模型键，degraded 标识是否发生降级）</summary>
    public static void OnFirstToken(double elapsedMs, string? modelKey, bool degraded)
        => FirstTokenDuration.Record(elapsedMs,
            new KeyValuePair<string, object?>("model", string.IsNullOrWhiteSpace(modelKey) ? "unknown" : modelKey),
            new KeyValuePair<string, object?>("degraded", degraded ? "true" : "false"));

    private static readonly Counter<long> ModelStepLimitCounter =
        Meter.CreateCounter<long>("ai.agent.model_step_limit", "{time}", "达到模型步骤上限触发软收口次数");

    private static readonly Counter<long> LlmRetryCounter =
        Meter.CreateCounter<long>("ai.agent.llm_retry", "{time}", "模型瞬态重试次数（按结果分类）");

    private static readonly Counter<long> FinalizeSynthCounter =
        Meter.CreateCounter<long>("ai.agent.finalize_synth", "{time}", "终答合成兜底次数（按结果分类）");

    public static void OnModelStepLimit(string? modelKey)
        => ModelStepLimitCounter.Add(1, new KeyValuePair<string, object?>("model", SafeModel(modelKey)));

    public static void OnLlmRetry(string? modelKey, string outcome)
        => LlmRetryCounter.Add(1,
            new KeyValuePair<string, object?>("model", SafeModel(modelKey)),
            new KeyValuePair<string, object?>("outcome", outcome));

    public static void OnFinalizeSynth(string result)
        => FinalizeSynthCounter.Add(1, new KeyValuePair<string, object?>("result", result));

    private static readonly Counter<long> ChatRunActiveCounter =
        Meter.CreateCounter<long>("ai.chat.run.active", "{run}", "交互运行登记数");

    private static readonly Counter<long> ChatRunRunningCounter =
        Meter.CreateCounter<long>("ai.chat.run.running", "{run}", "交互运行进入执行态次数");

    private static readonly Counter<long> ChatRunStoppedCounter =
        Meter.CreateCounter<long>("ai.chat.run.stopped", "{run}", "交互运行分级停止请求数");

    private static readonly Counter<long> ChatRunAppendedCounter =
        Meter.CreateCounter<long>("ai.chat.run.appended", "{run}", "交互运行追加输入入队数");

    private static readonly Counter<long> ChatRunCompletedCounter =
        Meter.CreateCounter<long>("ai.chat.run.completed", "{run}", "交互运行收尾移除数");

    /// <summary>登记一次交互运行（活跃 + 进入执行态）。</summary>
    public static void OnRunActive() => ChatRunActiveCounter.Add(1);

    /// <summary>交互运行开始推进。</summary>
    public static void OnRunRunning() => ChatRunRunningCounter.Add(1);

    /// <summary>收到一次生效的分级停止信号（标签 mode 不携带正文）。</summary>
    public static void OnRunStopped(string mode)
        => ChatRunStoppedCounter.Add(1, new KeyValuePair<string, object?>("mode", mode ?? "graceful"));

    /// <summary>一条追加输入成功入队。</summary>
    public static void OnRunAppended() => ChatRunAppendedCounter.Add(1);

    /// <summary>运行结束统一移除。</summary>
    public static void OnRunCompleted() => ChatRunCompletedCounter.Add(1);

    private static readonly Counter<long> CitationAuditCounter =
        Meter.CreateCounter<long>("ai.citation.audit", "{check}", "引用审计逐条核验结果（按档位）");

    private static readonly Counter<long> CitationAuditCoverageCounter =
        Meter.CreateCounter<long>("ai.citation.audit.coverage", "{check}",
            "引用审计覆盖量（已核实/总数，比率由聚合得出；不含正文）");

    /// <summary>
    /// 记录一次引用审计结果：逐条按 result=verified/unverified 计数并按 mode 分档；
    /// 同时累计 total/verified 供运营侧聚合覆盖率。标签不含正文与片段定位。
    /// </summary>
    public static void OnCitationAudit(AiCitationAuditResult result, string mode)
    {
        var normalizedMode = string.IsNullOrWhiteSpace(mode) ? "warn" : mode;
        foreach (var item in result.Items)
        {
            CitationAuditCounter.Add(1,
                new KeyValuePair<string, object?>("result", item.Verified ? "verified" : "unverified"),
                new KeyValuePair<string, object?>("mode", normalizedMode));
        }

        CitationAuditCoverageCounter.Add(result.Summary.Total,
            new KeyValuePair<string, object?>("result", "total"),
            new KeyValuePair<string, object?>("mode", normalizedMode));
        CitationAuditCoverageCounter.Add(result.Summary.Verified,
            new KeyValuePair<string, object?>("result", "verified"),
            new KeyValuePair<string, object?>("mode", normalizedMode));
    }

    private static string SafeModel(string? modelKey)
        => string.IsNullOrWhiteSpace(modelKey) ? "unknown" : modelKey;
}
