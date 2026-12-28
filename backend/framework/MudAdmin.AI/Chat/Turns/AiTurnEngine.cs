using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.AI.Runtime;
using MudAdmin.AI.Tools;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI.Middleware;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>本轮模型调用 token 用量（未回传 UsageContent 时为 0，不影响主流程）。</summary>
internal readonly record struct TokenUsage(int Input, int Output)
{
    public static TokenUsage Add(TokenUsage current, AiModelUsage usage)
        => new(current.Input + usage.InputTokens, current.Output + usage.OutputTokens);
}

/// <summary>
/// 统一对话状态机：准备一次 → 逐尝试执行 → 配额/用量/落库/最终处理收尾。
/// 非流式与流式共用本引擎，仅「模型输出消费方式」不同（一次结果 vs 事件流）；
/// 同时实现 <see cref="IAiSubAgentInvoker"/>，子轮经同一状态机执行。
/// </summary>
internal sealed partial class AiTurnEngine(
    IAiTurnPlanner planner,
    AiModelFallbackResolver fallbackResolver,
    IAiQuotaLedger ledger,
    AiTurnAnswerSequencer sequencer,
    AiTurnPushCoordinator pushCoordinator,
    AiTurnStreamPump streamPump,
    IIdGenerator idGenerator,
    TimeProvider timeProvider,
    ILogger<AiTurnEngine> logger) : IAiSubAgentInvoker
{
    /// <summary>顶层非流式对话：返回聚合回复，内部仍复用状态机的统一收尾。</summary>
    public async Task<AiChatReply> RunAsync(AiChatRequest request, IAiTurnEventSink sink,
        CancellationToken ct = default)
    {
        var (reply, _) = await ExecuteNonStreamAsync(request, AiTurnCallContext.Root(idGenerator), sink, ct);
        return reply;
    }

    /// <summary>顶层流式对话：把归一化事件写入输出端后返回聚合回复（供入口兜底读取）。</summary>
    public async Task<AiChatReply> RunStreamAsync(AiChatRequest request, IAiTurnEventSink sink,
        CancellationToken ct = default)
    {
        var (reply, _) = await ExecuteStreamAsync(request, AiTurnCallContext.Root(idGenerator), sink, ct);
        return reply;
    }

    /// <summary>
    /// 子智能体调用：独立 threadId（不复用父会话历史）+ 父子轮归因；
    /// 深度超限保持治理业务码，其它异常降级为可读文本而非堆栈（由工具护栏转结构化信封）。
    /// </summary>
    public async Task<AiSubAgentResult> InvokeAsync(AiPublishedAgent subAgent, string input, string threadId,
        AiSubAgentCallContext context, CancellationToken ct = default)
    {
        if (context.Depth > context.MaxReferenceDepth)
        {
            throw new AiChatException(AiChatErrorCodes.AgentDepthExceeded,
                $"子智能体引用深度超过上限（{context.MaxReferenceDepth} 层），已拒绝调用");
        }

        var call = new AiTurnCallContext(idGenerator.NextId(), context.ParentTurnId, context.Depth,
            context.MaxReferenceDepth, subAgent.AgentId, context.Preview);
        var request = new AiChatRequest(NormalizeThreadId(threadId),
            [new AiChatMessage("user", input)], AgentId: subAgent.AgentId,
            PreviewAgentVersionId: context.Preview ? 0 : null, AutoRun: context.AutoRun);

        try
        {
            var collector = new AiReplyCollector();
            var (reply, tokens) = await ExecuteNonStreamAsync(request, call, collector, ct);
            return new AiSubAgentResult(reply.Content, tokens.Input, tokens.Output);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (AiChatException)
        {
            // 深度/不可用等治理错误保持业务码，由工具护栏转成结构化错误信封
            throw;
        }
        catch (Exception ex)
        {
            Log.LogSubAgentInvokeFailed(logger, ex, subAgent.AgentId);
            return new AiSubAgentResult($"子智能体「{subAgent.Name}」调用失败：{ex.Message}", 0, 0);
        }
    }

    private async Task<(AiChatReply Reply, TokenUsage Tokens)> ExecuteNonStreamAsync(AiChatRequest request,
        AiTurnCallContext call, IAiTurnEventSink sink, CancellationToken ct)
    {
        var startedAt = Stopwatch.GetTimestamp();
        var reservations = new List<AiQuotaReservation>();
        var degradedChain = new List<string>();
        var success = false;
        var attempted = false;
        var usageRecorded = false;
        AiTurnAttemptPlan plan = null!;
        var tokens = new TokenUsage(0, 0);
        IReadOnlyList<AiToolCallTrace>? traces = null;
        // 本轮助手消息 seq（先落库后构建回复，done/响应携带该值供即时反馈定位）
        AiChatTurnWriteResult? appended = null;

        try
        {
            (var preparation, var firstPlan) = await planner.PrepareAsync(request, call, this, ct);
            plan = firstPlan;
            await AiTurnPushCoordinator.BindAsync(plan, sink, ct).ConfigureAwait(false);
            BeginAutoRunBudget(request, plan);
            if (await sequencer.TryProbeShortcutAsync(preparation, plan, sink, startedAt, ct).ConfigureAwait(false)
                is { } probeShortcut)
            {
                attempted = true;
                tokens = probeShortcut.Tokens;
                usageRecorded = true;
                success = true;
                return probeShortcut;
            }

            if (!preparation.Preview)
            {
                reservations.Add(await ledger.ReserveAsync(plan, ct));
            }

            attempted = true;

            // 无命中/直返短路：掩码、落库、终帧回调与 done 帧由编排器一次收口
            var shortcut = await sequencer.TryShortcutAsync(preparation, plan, sink, startedAt, ct);
            if (shortcut is not null)
            {
                appended = shortcut.Appended;
                tokens = shortcut.Tokens;
                usageRecorded = shortcut.UsageRecorded;
                success = true;
                return (shortcut.Reply, tokens);
            }

            var pushStepCompleted = false;
            while (true)
            {
                // Push 安全边界：仅在模型/工具步骤完成后消费纠偏与停止信号
                var (boundaryPlan, stopRequested) = await AiTurnPushCoordinator.ConsumeBoundaryAsync(
                    plan, pushStepCompleted, ct);
                plan = boundaryPlan;
                if (stopRequested)
                {
                    break;
                }

                pushStepCompleted = true;

                AiModelRunResult result;
                try
                {
                    // immediate 停止必须能中断在途调用：把句柄取消源链接进本次步骤令牌
                    using var pushStopCancellation = AiTurnPushCoordinator.LinkStopCancellation(plan.AttemptScope, ct);
                    result = await sequencer.InvokeModelAsync(plan.AttemptScope, plan,
                        pushStopCancellation?.Token ?? ct).ConfigureAwait(false);
                    tokens = new TokenUsage(result.InputTokens, result.OutputTokens);
                    traces = result.ToolCallTraces;
                    if (preparation.AutoRun is { } autoRun)
                    {
                        autoRun.PendingAction = plan.AttemptScope.ToolScope.Proposals.TakePending();
                    }
                }
                catch (OperationCanceledException) when (AiTurnPushCoordinator.IsPushStopCancellation(plan, ct))
                {
                    // immediate 停止打断在途尝试：退出主循环并按分级停止语义保留部分产物收口
                    break;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    // 只有模型调用本身失败才允许降级；掩码/落库/推荐失败必须原样上抛
                    var fallback = await fallbackResolver.ResolveAsync(plan.Model, ct);
                    if (fallback is null)
                    {
                        ExceptionDispatchInfo.Capture(ex).Throw();
                    }

                    Log.LogModelCallFailed(logger, ex, plan.Model.ModelKey, fallback.ModelKey);
                    degradedChain.Add(plan.Model.ModelKey);

                    if (!preparation.Preview)
                    {
                        await ReleaseQuietlyAsync(reservations, ct);
                        reservations.Clear();
                    }

                    plan = await planner.PrepareFallbackAsync(preparation, fallback, call, this, ct);
                    plan = plan with { DegradedFrom = BuildDegradedChain(degradedChain, plan.Model.ModelKey) };
                    // 降级重投重建了尝试作用域：重新绑定 Push 句柄/输出端，否则本轮丢失纠偏与停止能力
                    await AiTurnPushCoordinator.BindAsync(plan, sink, ct).ConfigureAwait(false);
                    if (!preparation.Preview)
                    {
                        reservations.Add(await ledger.ReserveAsync(plan, ct));
                    }

                    continue;
                }

                var strictShortcut = await sequencer.TryStrictNoHitAsync(plan, tokens, sink, startedAt, ct)
                    .ConfigureAwait(false);
                if (strictShortcut is not null)
                {
                    appended = strictShortcut.Appended;
                    usageRecorded = strictShortcut.UsageRecorded;
                    success = true;
                    return (strictShortcut.Reply, strictShortcut.Tokens);
                }

                (result, plan, tokens) = await sequencer.ApplySynthesisFallbackAsync(result, plan, tokens, ct)
                    .ConfigureAwait(false);

                string answer;
                (plan, answer) = await sequencer.BindCitationsAsync(plan, result.Answer, ct);
                string? persistedReasoning;
                (persistedReasoning, appended) = await sequencer.MaskAndAppendAsync(plan, answer, result.Reasoning,
                    tokens, startedAt, ct);

                var recommendations = await sequencer.RecommendAsync(plan, answer, sink, ct);
                if (!preparation.Preview)
                {
                    await sequencer.WriteUsageIfNeededAsync(plan, success: true, stream: false, startedAt, tokens,
                        plan.DegradedFrom);
                    usageRecorded = true;
                }

                var reply = await sequencer.AfterAgentAndBuildAsync(plan, answer, persistedReasoning, tokens,
                    recommendations, traces, appended?.AssistantSeq, startedAt, ct);
                // 先置成功再回调输出端：sink 写失败不应把已服务的一轮改成「失败并归还预扣」
                success = true;
                await sink.OnCompletedAsync(plan, reply, ct);
                return (reply, tokens);
            }

            // 主循环只由 Push 停止判定退出：保留部分产物并按分级停止语义收口
            var stopped = await sequencer.CompletePushStoppedAsync(plan, tokens, sink, startedAt, ct)
                .ConfigureAwait(false);
            appended = stopped.Appended;
            usageRecorded = stopped.UsageRecorded;
            success = true;
            return (stopped.Reply, stopped.Tokens);
        }
        finally
        {
            await SettleNonStreamFinallyAsync(plan, success, attempted, usageRecorded, tokens, reservations,
                startedAt).ConfigureAwait(false);
        }
    }

    /// <summary>非流式收尾：成功按输出量结算、失败归还预扣，并补写漏记的对话用量。</summary>
    private async Task SettleNonStreamFinallyAsync(AiTurnAttemptPlan plan, bool success, bool attempted,
        bool usageRecorded, TokenUsage tokens, List<AiQuotaReservation> reservations, long startedAt)
    {
        await pushCoordinator.CompleteQuietlyAsync(plan).ConfigureAwait(false);
        if (!attempted || plan.Preparation.Preview)
        {
            // 配置阶段失败不结算；预览轮次不占配额、不落库
        }
        else
        {
            if (success)
            {
                await ledger.CommitOutputAsync(plan.Model.ModelKey, tokens.Output, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            else
            {
                await ReleaseQuietlyAsync(reservations, CancellationToken.None).ConfigureAwait(false);
            }

            if (!usageRecorded)
            {
                await sequencer.WriteUsageIfNeededAsync(plan, success, stream: false, startedAt, tokens,
                    plan.DegradedFrom).ConfigureAwait(false);
            }
        }
    }

    private async Task<(AiChatReply Reply, TokenUsage Tokens)> ExecuteStreamAsync(AiChatRequest request,
        AiTurnCallContext call, IAiTurnEventSink sink, CancellationToken ct)
    {
        var startedAt = Stopwatch.GetTimestamp();
        var reservations = new List<AiQuotaReservation>();
        var degradedChain = new List<string>();
        // 流式可变状态：掩码滑窗在短路分支前补齐，正文/用量与收尾标记由泵与引擎共享
        var state = new AiTurnStreamState(null!, null!, sink, reservations, degradedChain,
            null!, null!, startedAt);

        try
        {
            (var preparation, var firstPlan) = await planner.PrepareAsync(request, call, this, ct);
            state.Preparation = preparation;
            state.Plan = firstPlan;
            await AiTurnPushCoordinator.BindAsync(state.Plan, sink, ct).ConfigureAwait(false);
            BeginAutoRunBudget(request, state.Plan);
            if (await sequencer.TryRunCompiledProbeAsync(preparation, state.Plan, ct) is { } probe)
            {
                state.ServiceAttempted = true;
                state.Completed = true;
                state.Tokens = new TokenUsage(probe.InputTokens, probe.OutputTokens);
                var visibleProbe = await sequencer.MaskAsync(probe.Answer, ct);
                if (visibleProbe.Length > 0)
                {
                    state.Answer.Append(visibleProbe);
                    await sink.OnTextDeltaAsync(state.Plan, visibleProbe, ct);
                    state.Served = true;
                    state.MarkFirstToken();
                }

                string boundProbe;
                IReadOnlyList<AiChatCitation> probeCitations;
                // 探测终帧沿用编排器的引用绑定口径，但不回写计划（与原实现一致，回复引用仍取准备阶段全集）
                var (citationPlan, boundAnswer) =
                    await sequencer.BindCitationsAsync(state.Plan, state.Answer.ToString(), ct);
                boundProbe = boundAnswer;
                probeCitations = citationPlan.Preparation.Citations;
                if (!string.Equals(boundProbe, state.Answer.ToString(), StringComparison.Ordinal))
                {
                    state.Answer.Clear();
                    state.Answer.Append(boundProbe);
                    await sink.OnAnswerFinalAsync(state.Plan, boundProbe, ct);
                }

                state.Plan = state.Plan with
                    { Preparation = state.Plan.Preparation with { Citations = probeCitations } };
                if (probeCitations.Count > 0)
                {
                    await sink.OnCitationsAsync(state.Plan, probeCitations, ct);
                }

                if (!preparation.Preview)
                {
                    state.Appended = await sequencer.AppendIfNeededAsync(state.Plan, state.Answer.ToString(),
                        state.Tokens, state.Plan.DegradedFrom, startedAt);
                }

                state.TurnAppended = true;
                state.UsageRecorded = true;
                state.QuotaSettled = state.Served;
                var probeStreamReasoning = sequencer.PersistableReasoning(state.Reasoning.ToString());
                await sequencer.AfterSuccessAsync(state.Plan.AttemptScope, state.Answer.ToString(),
                    probeStreamReasoning, state.Tokens, ct);
                var probeStreamReply = AiTurnAnswerSequencer.BuildReply(state.Plan, state.Answer.ToString(),
                    probeStreamReasoning, [], state.Tokens,
                    assistantSeq: state.Appended?.AssistantSeq, completedAt: timeProvider.GetUtcNow().UtcDateTime,
                    durationMs: AiTurnAnswerSequencer.DurationMs(startedAt));
                await sink.OnCompletedAsync(state.Plan, probeStreamReply, ct);
                return (probeStreamReply, state.Tokens);
            }

            if (!preparation.Preview)
            {
                reservations.Add(await ledger.ReserveAsync(state.Plan, ct));
            }

            state.Mask = await sequencer.StartStreamingMaskAsync(ct);
            state.ReasoningMask = await sequencer.StartStreamingMaskAsync(ct);

            if (state.Plan.ContextReset)
            {
                await sink.OnContextResetAsync(state.Plan, ct);
            }

            // 无命中/直返短路：掩码滑窗、落库、终帧回调与 done 帧由泵一次收口
            var shortcut = await streamPump.TryShortcutAsync(state, ct);
            if (shortcut is not null)
            {
                return shortcut.Value;
            }

            state.ServiceAttempted = true;
            return await streamPump.RunAsync(state, call, this, ct).ConfigureAwait(false);

        }
        finally
        {
            await CompleteStreamFinallyAsync(state, reservations, startedAt).ConfigureAwait(false);
        }
    }

    /// <summary>流式收尾：Push 归位、未完成部分的兜底落库/用量与配额结算。</summary>
    private async Task CompleteStreamFinallyAsync(AiTurnStreamState state,
        List<AiQuotaReservation> reservations, long startedAt)
    {
        await pushCoordinator.CompleteQuietlyAsync(state.Plan).ConfigureAwait(false);

        if (state.ServiceAttempted && !state.Preparation.Preview)
        {
            // 主路径已先落库；此处只兜底「未完成即退出」的部分产出（失败/取消）
            if (!state.NoHitAppended && !state.TurnAppended)
            {
                await sequencer.AppendIfNeededAsync(state.Plan, state.Answer.ToString(), state.Tokens,
                    state.Plan.DegradedFrom, startedAt,
                    sequencer.PersistableReasoning(state.Reasoning.ToString())).ConfigureAwait(false);
            }

            if (!state.UsageRecorded)
            {
                await sequencer.WriteUsageIfNeededAsync(state.Plan, state.Completed, stream: true, startedAt,
                    state.Tokens, state.Plan.DegradedFrom).ConfigureAwait(false);
            }
        }

        if (state.Preparation is null || state.Preparation.Preview)
        {
            // 准备阶段失败（如 AI 未启用）或预览轮次：尚无轮次级配额与用量可收尾
        }
        else if (!state.QuotaSettled && !state.Served)
        {
            await ReleaseQuietlyAsync(reservations, CancellationToken.None).ConfigureAwait(false);
        }
        else
        {
            await ledger.CommitOutputAsync(state.Plan.Model.ModelKey, state.Tokens.Output, CancellationToken.None)
                .ConfigureAwait(false);
        }
    }

    /// <summary>顶层请求只初始化一次自动运行预算；子轮复用同一作用域实例，不重置已消耗计数。</summary>
    private static void BeginAutoRunBudget(AiChatRequest request, AiTurnAttemptPlan plan)
    {
        if (request.AutoRun is { } autoRun && plan.AttemptScope.AutoRun is { } budget && !budget.IsActive)
        {
            budget.Begin(autoRun.RunKey, Math.Max(1, autoRun.MaxTurns ?? 1));
        }
    }

    /// <summary>构造降级链文本（m1→m2→m3）；无降级返回 null。</summary>
    internal static string? BuildDegradedChain(IReadOnlyList<string> failedKeys, string currentKey)
        => failedKeys.Count == 0
            ? null
            : string.Join("→", failedKeys.Append(currentKey));

    /// <summary>子会话 threadId 规范化：限长且不含 ':'，超长按 SHA256 前 32 位十六进制折叠。</summary>
    internal static string NormalizeThreadId(string threadId)
        => AiSessionKeys.IsValid(threadId)
            ? threadId
            : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(threadId)))[..32];

    private async ValueTask ReleaseQuietlyAsync(IReadOnlyList<AiQuotaReservation> reservations,
        CancellationToken ct)
    {
        try
        {
            await ledger.ReleaseAsync(reservations, ct);
        }
        catch (Exception ex)
        {
            Log.LogQuotaReleaseFailed(logger, ex);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 模型调用失败（modelKey={FailedModelKey}），降级至 {FallbackModelKey}")]
        public static partial void LogModelCallFailed(ILogger logger, Exception exception, string failedModelKey,
            string fallbackModelKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 配额预扣归还失败，下一周期对账修正")]
        public static partial void LogQuotaReleaseFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "子智能体{SubAgentId}调用失败，降级为可读文本")]
        public static partial void LogSubAgentInvokeFailed(ILogger logger, Exception exception, long subAgentId);
    }
}
