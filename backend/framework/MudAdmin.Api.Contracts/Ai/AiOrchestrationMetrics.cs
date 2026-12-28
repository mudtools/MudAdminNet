using System.Diagnostics.Metrics;

using MudAdmin.SharedKernel.Diagnostics;

namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 编排运行时指标：工具成功率、审批时延、重试率、检查点恢复成功率、回放通过率。
/// <para>
/// Meter 名统一取自 <see cref="TelemetryNames.PlatformMeter"/>（<c>MudAdmin</c>），由宿主
/// <c>AddMudAdminObservability</c> 全量订阅，不新增自定义 Meter、不引入 exporter 依赖。
/// </para>
/// <para>
/// 口径：① 工具成功率 = <c>tool.call</c> 中 <c>result=success</c> 占比；② 审批时延 = <c>approval.wait</c>
/// （挂起落检查点至恢复取得执行权的耗时，按 <c>action</c> 拆分）；③ 重试率 =
/// <c>checkpoint.recover(result=restored)</c> / <c>run.started</c>（单飞 CAS 只推进一次）；
/// ④ 恢复成功率 = <c>restored</c> /（<c>restored+conflict+rejected</c>）；
/// ⑤ 回放通过率 = <c>replay.diff</c> 中 <c>result=same</c> 占比。
/// 维度只到闭合集合（结果 / 动作类型 / 工具名），不携带 runId、节点输出等高基数值。
/// </para>
/// </summary>
public static class AiOrchestrationMetrics
{
    /// <summary>平台业务 Meter 名（要求接入既有 <c>MudAdmin</c> Meter）</summary>
    public const string MeterName = TelemetryNames.PlatformMeter;

    private static readonly Meter Meter = new(MeterName);

    /// <summary>编排工具调用次数（标签 tool / result）</summary>
    private static readonly Counter<long> ToolCallCount =
        Meter.CreateCounter<long>("ai.orchestration.tool.call", "{call}", "编排工具调用次数");

    /// <summary>挂起等待人工至恢复执行的耗时（毫秒，标签 action）</summary>
    private static readonly Histogram<double> ApprovalWaitDuration =
        Meter.CreateHistogram<double>("ai.orchestration.approval.wait", "ms", "挂起等待人工至恢复执行的耗时");

    /// <summary>审批时延负样本丢弃次数（校时回拨或脏数据）</summary>
    private static readonly Counter<long> ApprovalWaitDroppedCount =
        Meter.CreateCounter<long>("ai.orchestration.approval.wait.dropped", "{sample}", "审批时延为负被丢弃的样本数");

    /// <summary>编排运行发起次数（重试率分母）</summary>
    private static readonly Counter<long> RunStartedCount =
        Meter.CreateCounter<long>("ai.orchestration.run.started", "{run}", "编排运行发起次数");

    /// <summary>检查点恢复结果（标签 result：restored / conflict / rejected）</summary>
    private static readonly Counter<long> CheckpointRecoverCount =
        Meter.CreateCounter<long>("ai.orchestration.checkpoint.recover", "{recover}", "检查点恢复结果");

    /// <summary>两次运行回放对比结果（标签 result：same / changed）</summary>
    private static readonly Counter<long> ReplayDiffCount =
        Meter.CreateCounter<long>("ai.orchestration.replay.diff", "{compare}", "两次运行回放对比结果");

    /// <summary>Push 纠偏下发结果（标签 result：applied / not_running / conflict / timeout）</summary>
    private static readonly Counter<long> PushPreemptCount =
        Meter.CreateCounter<long>("ai.push.preempt", "{preempt}", "Push 运行纠偏下发结果");

    /// <summary>Push 分级停止下发结果（标签 mode / result：graceful / immediate / not_running）</summary>
    private static readonly Counter<long> PushStopCount =
        Meter.CreateCounter<long>("ai.push.stop", "{stop}", "Push 分级停止下发结果");

    /// <summary>记录一次工具调用（result：success / failed；失败含护栏拒绝与异常）</summary>
    public static void OnToolInvoked(string? tool, bool success)
        => ToolCallCount.Add(1,
            new KeyValuePair<string, object?>("tool", string.IsNullOrWhiteSpace(tool) ? "unknown" : tool),
            new KeyValuePair<string, object?>("result", success ? "success" : "failed"));

    /// <summary>
    /// 记录一次挂起等待耗时（action：approval / user_fillup / tool_approval 等闭合取值）。
    /// 负值（结束早于检查点创建，通常为校时回拨）计入丢弃计数而不是静默上报。
    /// </summary>
    public static void OnApprovalWait(double elapsedMs, string? action)
    {
        if (elapsedMs < 0)
        {
            ApprovalWaitDroppedCount.Add(1);
            return;
        }

        ApprovalWaitDuration.Record(elapsedMs,
            new KeyValuePair<string, object?>("action", string.IsNullOrWhiteSpace(action) ? "unknown" : action));
    }

    /// <summary>记录一次编排运行发起（Pending → Running 开跑成功）</summary>
    public static void OnRunStarted()
        => RunStartedCount.Add(1);

    /// <summary>记录一次检查点恢复结果（result：restored 取得执行权 / conflict 单飞冲突 / rejected 校验拒绝）</summary>
    public static void OnCheckpointRecovered(string? result)
        => CheckpointRecoverCount.Add(1,
            new KeyValuePair<string, object?>("result", string.IsNullOrWhiteSpace(result) ? "unknown" : result));

    /// <summary>记录一次回放对比结果（same 行为一致 / changed 存在正文或路由漂移）</summary>
    public static void OnReplayDiff(bool same)
        => ReplayDiffCount.Add(1, new KeyValuePair<string, object?>("result", same ? "same" : "changed"));

    /// <summary>
    /// 记录一次 Push 纠偏下发（result：applied / not_running / conflict / timeout；无高基数维度）。
    /// </summary>
    public static void OnPushPreempt(bool applied, string? errorCode)
        => PushPreemptCount.Add(1,
            new KeyValuePair<string, object?>("result",
                applied ? "applied" : string.IsNullOrWhiteSpace(errorCode) ? "unknown" : errorCode));

    /// <summary>
    /// 记录一次 Push 分级停止下发（mode：graceful / immediate；result：stopped / rejected）。
    /// </summary>
    public static void OnPushStop(bool applied, string? modeOrError)
        => PushStopCount.Add(1,
            new KeyValuePair<string, object?>("mode",
                string.Equals(modeOrError, AiPushStopModes.Graceful, StringComparison.Ordinal)
                || string.Equals(modeOrError, AiPushStopModes.Immediate, StringComparison.Ordinal)
                    ? modeOrError!
                    : "unknown"),
            new KeyValuePair<string, object?>("result", applied ? "stopped" : "rejected"));

    private static readonly Counter<long> NodeRetryCounter =
        Meter.CreateCounter<long>("ai.workflow.node_retry", "{time}", "编排节点重试次数");

    private static readonly Counter<long> ReplayRecordedCallCounter =
        Meter.CreateCounter<long>("ai.replay.recorded_call", "{call}", "录制回放端口命中结果计数");

    public static void OnNodeRetry(string? nodeType, string outcome)
        => NodeRetryCounter.Add(1,
            new KeyValuePair<string, object?>("nodeType", string.IsNullOrWhiteSpace(nodeType) ? "unknown" : nodeType),
            new KeyValuePair<string, object?>("outcome", outcome));

    public static void OnReplayRecordedCall(string kind, string result)
        => ReplayRecordedCallCounter.Add(1,
            new KeyValuePair<string, object?>("kind", kind),
            new KeyValuePair<string, object?>("result", result));
}
