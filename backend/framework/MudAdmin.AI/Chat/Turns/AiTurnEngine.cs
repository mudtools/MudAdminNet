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
    IAiModelTurnRunner runner,
    AiModelFallbackResolver fallbackResolver,
    IAiQuotaLedger ledger,
    IAiChatUsageWriter usageWriter,
    IAiTurnRecorder recorder,
    IAiResponseFinalizer finalizer,
    IIdGenerator idGenerator,
    TimeProvider timeProvider,
    ILogger<AiTurnEngine> logger,
    AiMiddlewarePipeline middlewarePipeline) : IAiSubAgentInvoker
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
            await BindPushContextAsync(plan, sink, ct).ConfigureAwait(false);
            BeginAutoRunBudget(request, plan);
            if (await TryRunCompiledProbeAsync(preparation, plan, ct) is { } probe)
            {
                attempted = true;
                tokens = new TokenUsage(probe.InputTokens, probe.OutputTokens);
                (plan, var probeAnswer) = await BindCitationsSharedAsync(plan, probe.Answer, ct);
                var (probeReasoning, probeAppended) = await MaskAndAppendSharedAsync(plan, probeAnswer, null, tokens,
                    startedAt, ct);
                var probeRecommendations = await RecommendSharedAsync(plan, probeAnswer, sink, ct);
                var probeReply = await AfterAgentAndBuildSharedAsync(plan, probeAnswer, probeReasoning, tokens,
                    probeRecommendations, traces: null, probeAppended?.AssistantSeq, startedAt, ct);
                // 探测合成已按检索场景记录用量，此处只结算对话输出配额、不重复写对话用量行
                usageRecorded = true;
                success = true;
                await sink.OnCompletedAsync(plan, probeReply, ct);
                return (probeReply, tokens);
            }

            if (!preparation.Preview)
            {
                reservations.Add(await ledger.ReserveAsync(plan, ct));
            }

            attempted = true;

            if (preparation.NoHitReply is not null)
            {
                var visible = await finalizer.MaskAsync(preparation.NoHitReply, ct);
                if (!preparation.Preview)
                {
                    appended = await AppendIfNeededAsync(plan, visible, tokens, plan.DegradedFrom, startedAt);
                    await WriteUsageIfNeededAsync(plan, success: true, stream: false, startedAt, tokens,
                        plan.DegradedFrom);
                    usageRecorded = true;
                }

                await middlewarePipeline.AfterAgentAsync(plan.AttemptScope,
                    new AiTurnAgentOutcome(true, visible, Reasoning: null,
                        tokens.Input, tokens.Output, Error: null), ct);
                await sink.OnNoHitAsync(plan, visible, ct);
                var completedAt = timeProvider.GetUtcNow().UtcDateTime;
                var noHitReply = BuildReply(plan, visible, reasoning: null, recommendations: [], tokens,
                    assistantSeq: appended?.AssistantSeq, completedAt: completedAt,
                    durationMs: DurationMs(startedAt));
                await sink.OnCompletedAsync(plan, noHitReply, ct);
                success = true;
                return (noHitReply, tokens);
            }

            // 直返表命中：跳过模型调用，按成功终帧收尾（指令由 BeforeAgent 中间件提供）
            if (plan.DirectReply is not null)
            {
                var directVisible = await finalizer.MaskAsync(plan.DirectReply, ct);
                if (!preparation.Preview)
                {
                    appended = await AppendIfNeededAsync(plan, directVisible, tokens, plan.DegradedFrom, startedAt);
                    await WriteUsageIfNeededAsync(plan, success: true, stream: false, startedAt, tokens,
                        plan.DegradedFrom);
                    usageRecorded = true;
                }

                await middlewarePipeline.AfterAgentAsync(plan.AttemptScope,
                    new AiTurnAgentOutcome(true, directVisible, Reasoning: null,
                        tokens.Input, tokens.Output, Error: null), ct);
                var directCompletedAt = timeProvider.GetUtcNow().UtcDateTime;
                var directReply = BuildReply(plan, directVisible, reasoning: null, recommendations: [], tokens,
                    assistantSeq: appended?.AssistantSeq, completedAt: directCompletedAt,
                    durationMs: DurationMs(startedAt));
                await sink.OnCompletedAsync(plan, directReply, ct);
                success = true;
                return (directReply, tokens);
            }

            var pushStepCompleted = false;
            while (true)
            {
                // Push 安全边界：仅在模型/工具步骤完成后消费纠偏与停止信号
                if (plan.AttemptScope.Push is { } pushHandle)
                {
                    await pushHandle.HeartbeatAsync(ct).ConfigureAwait(false);
                    var (preemptApplied, correction, preemptTimedOut) =
                        await pushHandle.ConsumePreemptAsync(ct).ConfigureAwait(false);
                    if (preemptApplied && !string.IsNullOrEmpty(correction))
                    {
                        plan = plan with
                        {
                            Messages = [.. plan.Messages,
                                new ChatMessage(ChatRole.User, BuildPushPreemptInstruction(correction))]
                        };
                        if (plan.AttemptScope.Sink is { } pushSink)
                        {
                            await pushSink.OnPhaseAsync(plan, AiChatStreamPhases.PreemptApplied,
                                "已应用运行纠偏", null, ct).ConfigureAwait(false);
                        }
                    }
                    else if (preemptTimedOut)
                    {
                        if (plan.AttemptScope.Sink is { } ignoredSink)
                        {
                            await ignoredSink.OnPhaseAsync(plan, AiChatStreamPhases.PreemptIgnored,
                                "运行纠偏超时未生效，本轮已忽略", null, ct).ConfigureAwait(false);
                        }
                    }

                    // 循环的唯一出口即本判定（graceful：步骤后停；immediate：立即请求也在此收口）
                    if (pushHandle.IsStopRequested && (pushHandle.IsImmediateStop || pushStepCompleted))
                    {
                        break;
                    }
                }

                pushStepCompleted = true;

                AiModelRunResult result;
                try
                {
                    // immediate 停止必须能中断在途调用：把句柄取消源链接进本次步骤令牌
                    using var pushStopCancellation = LinkPushStopCancellation(plan.AttemptScope, ct);
                    result = await middlewarePipeline.WrapModelAsync(plan.AttemptScope, plan,
                        (innerPlan, innerCt) => new ValueTask<AiModelRunResult>(
                            runner.InvokeAsync(innerPlan, innerCt)),
                        pushStopCancellation?.Token ?? ct);
                    tokens = new TokenUsage(result.InputTokens, result.OutputTokens);
                    traces = result.ToolCallTraces;
                    if (preparation.AutoRun is { } autoRun)
                    {
                        autoRun.PendingAction = plan.AttemptScope.ToolScope.Proposals.TakePending();
                    }
                }
                catch (OperationCanceledException) when (IsPushStopCancellation(plan, ct))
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
                    await BindPushContextAsync(plan, sink, ct).ConfigureAwait(false);
                    if (!preparation.Preview)
                    {
                        reservations.Add(await ledger.ReserveAsync(plan, ct));
                    }

                    continue;
                }

                // Agentic 严格无命中：全部轮次零命中即短路为预设话术，不走引用绑定（判定在终帧）
                if (IsAgenticStrictNoHit(plan))
                {
                    var strictVisible = await finalizer.MaskAsync(ResolveStrictNoHitReply(plan), ct);
                    if (!preparation.Preview)
                    {
                        appended = await AppendIfNeededAsync(plan, strictVisible, tokens, plan.DegradedFrom,
                            startedAt);
                        await WriteUsageIfNeededAsync(plan, success: true, stream: false, startedAt, tokens,
                            plan.DegradedFrom);
                        usageRecorded = true;
                    }

                    await middlewarePipeline.AfterAgentAsync(plan.AttemptScope,
                        new AiTurnAgentOutcome(true, strictVisible, Reasoning: null,
                            tokens.Input, tokens.Output, Error: null), ct);
                    await sink.OnNoHitAsync(plan, strictVisible, ct);
                    var strictCompletedAt = timeProvider.GetUtcNow().UtcDateTime;
                    var strictReply = BuildReply(plan, strictVisible, reasoning: null, recommendations: [], tokens,
                        assistantSeq: appended?.AssistantSeq, completedAt: strictCompletedAt,
                        durationMs: DurationMs(startedAt));
                    await sink.OnCompletedAsync(plan, strictReply, ct);
                    success = true;
                    return (strictReply, tokens);
                }

                if (string.IsNullOrWhiteSpace(result.Answer)
                    && plan.AttemptScope.Synthesis is { Enabled: true }
                    && ShouldAttemptSynthesis(hasDeliveredVisibleText: false, pushStopped: false, modelError: null, ct))
                {
                    if (await TrySynthesizeAnswerAsync(plan, ct) is { } synthesis)
                    {
                        AiChatMetrics.OnFinalizeSynth("success");
                        result = result with { Answer = synthesis.Answer };
                        tokens = new TokenUsage(tokens.Input + synthesis.InputTokens,
                            tokens.Output + synthesis.OutputTokens);
                        plan = plan with { Model = synthesis.Model };
                    }
                    else
                    {
                        AiChatMetrics.OnFinalizeSynth("failed");
                        result = result with { Answer = SynthesisFailedFallbackReply };
                    }
                }

                string answer;
                (plan, answer) = await BindCitationsSharedAsync(plan, result.Answer, ct);
                string? persistedReasoning;
                (persistedReasoning, appended) = await MaskAndAppendSharedAsync(plan, answer, result.Reasoning,
                    tokens, startedAt, ct);

                var recommendations = await RecommendSharedAsync(plan, answer, sink, ct);
                if (!preparation.Preview)
                {
                    await WriteUsageIfNeededAsync(plan, success: true, stream: false, startedAt, tokens,
                        plan.DegradedFrom);
                    usageRecorded = true;
                }

                var reply = await AfterAgentAndBuildSharedAsync(plan, answer, persistedReasoning, tokens,
                    recommendations, traces, appended?.AssistantSeq, startedAt, ct);
                // 先置成功再回调输出端：sink 写失败不应把已服务的一轮改成「失败并归还预扣」
                success = true;
                await sink.OnCompletedAsync(plan, reply, ct);
                return (reply, tokens);
            }

            // 主循环只由 Push 停止判定退出：保留部分产物并按分级停止语义收口
            {
                var stoppedVisible = await finalizer.MaskAsync(PushStoppedReply, ct);
                if (!preparation.Preview)
                {
                    appended = await AppendIfNeededAsync(plan, stoppedVisible, tokens, plan.DegradedFrom, startedAt);
                    await WriteUsageIfNeededAsync(plan, success: true, stream: false, startedAt, tokens,
                        plan.DegradedFrom);
                    usageRecorded = true;
                }

                await middlewarePipeline.AfterAgentAsync(plan.AttemptScope,
                    new AiTurnAgentOutcome(true, stoppedVisible, Reasoning: null,
                        tokens.Input, tokens.Output, Error: null), ct);
                if (plan.AttemptScope.Sink is { } stoppedSink)
                {
                    await stoppedSink.OnPhaseAsync(plan, AiChatStreamPhases.Stopped, PushStoppedReply, null, ct);
                }

                var stoppedCompletedAt = timeProvider.GetUtcNow().UtcDateTime;
                var stoppedReply = BuildReply(plan, stoppedVisible, reasoning: null, recommendations: [], tokens,
                    assistantSeq: appended?.AssistantSeq, completedAt: stoppedCompletedAt,
                    durationMs: DurationMs(startedAt));
                success = true;
                await sink.OnCompletedAsync(plan, stoppedReply, ct);
                return (stoppedReply, tokens);
            }
        }
        finally
        {
            await CompletePushQuietlyAsync(plan);
            if (!attempted || plan.Preparation.Preview)
            {
                // 配置阶段失败不结算；预览轮次不占配额、不落库
            }
            else
            {
                if (success)
                {
                    await ledger.CommitOutputAsync(plan.Model.ModelKey, tokens.Output, CancellationToken.None);
                }
                else
                {
                    await ReleaseQuietlyAsync(reservations, CancellationToken.None);
                }

                if (!usageRecorded)
                {
                    await WriteUsageIfNeededAsync(plan, success, stream: false, startedAt, tokens,
                        plan.DegradedFrom);
                }
            }
        }
    }

    private async Task<(AiChatReply Reply, TokenUsage Tokens)> ExecuteStreamAsync(AiChatRequest request,
        AiTurnCallContext call, IAiTurnEventSink sink, CancellationToken ct)
    {
        var startedAt = Stopwatch.GetTimestamp();
        var reservations = new List<AiQuotaReservation>();
        var degradedChain = new List<string>();
        var toolCalls = new Dictionary<string, (string Name, string ToolName, long Started, string? SubAgentName)>(
            StringComparer.Ordinal);
        List<AiToolCallTrace>? traces = null;
        var answer = new StringBuilder();
        var reasoning = new StringBuilder();
        var tokens = new TokenUsage(0, 0);
        var completed = false;
        var serviceAttempted = false;
        var usageRecorded = false;
        // 无命中短路分支已自行落库，收尾不得再追加空内容（否则产生重复轮次记录）
        var noHitAppended = false;
        // 主路径已「先落库后 done 帧」，收尾据此避免重复追加
        var turnAppended = false;
        AiChatTurnWriteResult? appended = null;
        var quotaSettled = false;
        var served = false;
        var firstTokenRecorded = false;
        IAsyncEnumerator<AiModelStreamEvent>? events = null;
        IAsyncDisposable? raw = null;
        AiTurnPreparation preparation = null!;
        AiTurnAttemptPlan plan = null!;

        try
        {
            (preparation, var firstPlan) = await planner.PrepareAsync(request, call, this, ct);
            plan = firstPlan;
            await BindPushContextAsync(plan, sink, ct).ConfigureAwait(false);
            BeginAutoRunBudget(request, plan);
            if (await TryRunCompiledProbeAsync(preparation, plan, ct) is { } probe)
            {
                serviceAttempted = true;
                completed = true;
                tokens = new TokenUsage(probe.InputTokens, probe.OutputTokens);
                var visibleProbe = await finalizer.MaskAsync(probe.Answer, ct);
                if (visibleProbe.Length > 0)
                {
                    answer.Append(visibleProbe);
                    await sink.OnTextDeltaAsync(plan, visibleProbe, ct);
                    served = true;
                    AiChatMetrics.OnFirstToken(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
                        plan.Model.ModelKey, plan.DegradedFrom is not null);
                    firstTokenRecorded = true;
                }

                string boundProbe;
                IReadOnlyList<AiChatCitation> probeCitations;
                (boundProbe, probeCitations) = await finalizer.FinalizeAnswerAsync(preparation, answer.ToString(), ct,
                    plan.AttemptScope.Retrieval);
                if (!string.Equals(boundProbe, answer.ToString(), StringComparison.Ordinal))
                {
                    answer.Clear();
                    answer.Append(boundProbe);
                    await sink.OnAnswerFinalAsync(plan, boundProbe, ct);
                }

                plan = plan with { Preparation = plan.Preparation with { Citations = probeCitations } };
                if (probeCitations.Count > 0)
                {
                    await sink.OnCitationsAsync(plan, probeCitations, ct);
                }

                if (!preparation.Preview)
                {
                    appended = await AppendIfNeededAsync(plan, answer.ToString(), tokens, plan.DegradedFrom, startedAt);
                }

                turnAppended = true;
                usageRecorded = true;
                quotaSettled = served;
                var probeStreamReasoning = finalizer.PersistableReasoning(reasoning.ToString());
                await middlewarePipeline.AfterAgentAsync(plan.AttemptScope,
                    new AiTurnAgentOutcome(true, answer.ToString(), probeStreamReasoning, tokens.Input,
                        tokens.Output, Error: null), ct);
                var probeStreamReply = BuildReply(plan, answer.ToString(), probeStreamReasoning, [], tokens,
                    assistantSeq: appended?.AssistantSeq, completedAt: timeProvider.GetUtcNow().UtcDateTime,
                    durationMs: DurationMs(startedAt));
                await sink.OnCompletedAsync(plan, probeStreamReply, ct);
                return (probeStreamReply, tokens);
            }

            if (!preparation.Preview)
            {
                reservations.Add(await ledger.ReserveAsync(plan, ct));
            }

            var mask = await finalizer.StartStreamingMaskAsync(ct);
            var reasoningMask = await finalizer.StartStreamingMaskAsync(ct);

            if (plan.ContextReset)
            {
                await sink.OnContextResetAsync(plan, ct);
            }

            if (preparation.NoHitReply is not null)
            {
                serviceAttempted = true;
                var visible = mask.Push(preparation.NoHitReply) + mask.Flush();
                if (!preparation.Preview)
                {
                    appended = await AppendIfNeededAsync(plan, visible, tokens, plan.DegradedFrom, startedAt);
                    await WriteUsageIfNeededAsync(plan, success: true, stream: true, startedAt, tokens,
                        plan.DegradedFrom);
                }

                usageRecorded = true;
                noHitAppended = true;
                turnAppended = true;
                completed = true;
                quotaSettled = visible.Length > 0;
                served = quotaSettled;

                await middlewarePipeline.AfterAgentAsync(plan.AttemptScope,
                    new AiTurnAgentOutcome(true, visible, Reasoning: null,
                        tokens.Input, tokens.Output, Error: null), ct);
                await sink.OnNoHitAsync(plan, visible, ct);
                var noHitCompletedAt = timeProvider.GetUtcNow().UtcDateTime;
                var noHitReply = BuildReply(plan, visible, reasoning: null, recommendations: [], tokens,
                    assistantSeq: appended?.AssistantSeq, completedAt: noHitCompletedAt,
                    durationMs: DurationMs(startedAt));
                await sink.OnCompletedAsync(plan, noHitReply, ct);
                return (noHitReply, tokens);
            }

            // 直返表命中：跳过模型调用，正文仍过掩码滑窗后按流式终帧收尾
            if (plan.DirectReply is not null)
            {
                serviceAttempted = true;
                var directVisible = mask.Push(plan.DirectReply) + mask.Flush();
                if (!preparation.Preview)
                {
                    appended = await AppendIfNeededAsync(plan, directVisible, tokens, plan.DegradedFrom, startedAt);
                    await WriteUsageIfNeededAsync(plan, success: true, stream: true, startedAt, tokens,
                        plan.DegradedFrom);
                }

                usageRecorded = true;
                turnAppended = true;
                completed = true;
                quotaSettled = directVisible.Length > 0;
                served = quotaSettled;

                if (directVisible.Length > 0)
                {
                    await sink.OnTextDeltaAsync(plan, directVisible, ct);
                }

                await middlewarePipeline.AfterAgentAsync(plan.AttemptScope,
                    new AiTurnAgentOutcome(true, directVisible, Reasoning: null,
                        tokens.Input, tokens.Output, Error: null), ct);
                var directCompletedAt = timeProvider.GetUtcNow().UtcDateTime;
                var directReply = BuildReply(plan, directVisible, reasoning: null, recommendations: [], tokens,
                    assistantSeq: appended?.AssistantSeq, completedAt: directCompletedAt,
                    durationMs: DurationMs(startedAt));
                await sink.OnCompletedAsync(plan, directReply, ct);
                return (directReply, tokens);
            }

            serviceAttempted = true;
            var pushStopRequested = false;
            var pushStepCompleted = false;
            while (true)
            {
                // Push 安全边界：流已开启时信号在「下一次开流之前」消费，避免破坏在途事件枚举
                if (plan.AttemptScope.Push is { } pushHandle)
                {
                    await pushHandle.HeartbeatAsync(ct).ConfigureAwait(false);
                    var (preemptApplied, correction, preemptTimedOut) =
                        await pushHandle.ConsumePreemptAsync(ct).ConfigureAwait(false);
                    if (preemptApplied && !string.IsNullOrEmpty(correction))
                    {
                        plan = plan with
                        {
                            Messages = [.. plan.Messages,
                                new ChatMessage(ChatRole.User, BuildPushPreemptInstruction(correction))]
                        };
                        if (plan.AttemptScope.Sink is { } pushSink)
                        {
                            await pushSink.OnPhaseAsync(plan, AiChatStreamPhases.PreemptApplied,
                                "已应用运行纠偏", null, ct).ConfigureAwait(false);
                        }
                    }
                    else if (preemptTimedOut)
                    {
                        if (plan.AttemptScope.Sink is { } ignoredSink)
                        {
                            await ignoredSink.OnPhaseAsync(plan, AiChatStreamPhases.PreemptIgnored,
                                "运行纠偏超时未生效，本轮已忽略", null, ct).ConfigureAwait(false);
                        }
                    }

                    if (pushHandle.IsStopRequested && (pushHandle.IsImmediateStop || pushStepCompleted))
                    {
                        pushStopRequested = true;
                        break;
                    }
                }

                pushStepCompleted = true;

                AiModelStreamSession session;
                try
                {
                    // immediate 停止必须能中断在途调用：流首帧前同样受句柄取消源约束
                    using var pushStopCancellation = LinkPushStopCancellation(plan.AttemptScope, ct);
                    session = await middlewarePipeline.WrapModelAsync(plan.AttemptScope, plan,
                        (innerPlan, innerCt) => new ValueTask<AiModelStreamSession>(
                            runner.OpenStreamAsync(innerPlan, innerCt)),
                        pushStopCancellation?.Token ?? ct);
                }
                catch (OperationCanceledException) when (IsPushStopCancellation(plan, ct))
                {
                    pushStopRequested = true;
                    break;
                }

                raw = session.RawEnumerator;
                if (session.Exception is null)
                {
                    events = session.Enumerator;
                    break;
                }

                var fallback = await fallbackResolver.ResolveAsync(plan.Model, ct);
                if (fallback is null)
                {
                    ExceptionDispatchInfo.Capture(session.Exception).Throw();
                }

                Log.LogStreamFirstFrameFailed(logger, session.Exception, plan.Model.ModelKey, fallback.ModelKey);
                degradedChain.Add(plan.Model.ModelKey);

                if (!preparation.Preview)
                {
                    await ReleaseQuietlyAsync(reservations, ct);
                    reservations.Clear();
                }

                plan = await planner.PrepareFallbackAsync(preparation, fallback, call, this, ct);
                plan = plan with { DegradedFrom = BuildDegradedChain(degradedChain, plan.Model.ModelKey) };
                // 降级重投重建了尝试作用域：重新绑定 Push 句柄/输出端，否则本轮丢失纠偏与停止能力
                await BindPushContextAsync(plan, sink, ct).ConfigureAwait(false);
                if (!preparation.Preview)
                {
                    reservations.Add(await ledger.ReserveAsync(plan, ct));
                }
            }

            if (events is not null)
            {
                while (true)
                {
                    // 输出重写：归一化事件进入引擎事件循环前统一过中间件（默认恒等）
                    var modelEvent = await middlewarePipeline.AfterModelRewriteAsync(plan.AttemptScope,
                        events.Current, ct);
                    switch (modelEvent)
                    {
                        case AiModelToolStarted started:
                            var subAgentName = ResolveSubAgentName(plan, started.ToolName);
                            var display = subAgentName ?? AiToolDisplayNames.Resolve(started.ToolName);
                            toolCalls[started.CallId] = (display, started.ToolName, Stopwatch.GetTimestamp(),
                                subAgentName);
                            await sink.OnPhaseAsync(plan, "tool_call",
                                ResolveToolPhaseText(subAgentName, started.ToolName, display), null, ct);
                            break;

                        case AiModelToolCompleted completedTool:
                            var state = toolCalls.Remove(completedTool.CallId, out var toolState)
                                ? toolState
                                : ("工具", string.Empty, 0L, null);
                            var elapsed = state.Started > 0
                                ? Stopwatch.GetElapsedTime(state.Started).TotalMilliseconds
                                : 0;

                            AiSubAgentCallInfo? subAgentInfo = null;
                            if (state.SubAgentName is not null
                                && plan.AttemptScope.SubContext?.Invocations.TryDequeue(out var invocation) == true)
                            {
                                subAgentInfo = invocation with { DurationMs = Math.Max(invocation.DurationMs, elapsed) };
                            }

                            var phaseText = subAgentInfo is { } info
                                ? $"已调用子智能体「{info.Name}」（{Math.Max(0, (int)info.DurationMs)}ms · "
                                    + $"{info.InputTokens}/{info.OutputTokens} token）"
                                : $"{state.Name}完成（{Math.Max(0, (int)elapsed)}ms）";
                            await sink.OnPhaseAsync(plan, "tool_result", phaseText, subAgentInfo, ct);

                            if (plan.Preparation.AutoRun is not null)
                            {
                                traces ??= [];
                                traces.Add(new AiToolCallTrace(state.ToolName,
                                    ResultSummary: null, DurationMs: Math.Max(0, (int)elapsed)));
                            }

                            if (plan.AttemptScope.ToolScope.Proposals.TakePending() is { } pending)
                            {
                                await sink.OnPendingActionAsync(plan, pending, ct);
                            }

                            break;

                        case AiModelReasoningDelta reasoningDelta:
                            var visibleReasoning = reasoningMask.Push(reasoningDelta.Text);
                            if (visibleReasoning.Length > 0)
                            {
                                reasoning.Append(visibleReasoning);
                                await sink.OnReasoningDeltaAsync(plan, visibleReasoning, ct);
                            }

                            break;

                        case AiModelTextDelta textDelta:
                            // 增量过滑窗，可能返回空串（仍在词边界窗口内）
                            var text = mask.Push(textDelta.Text);
                            if (text.Length > 0)
                            {
                                answer.Append(text);
                                await sink.OnTextDeltaAsync(plan, text, ct);
                                // 只有真正交付到输出端且未被取消的帧才算已服务
                                if (!ct.IsCancellationRequested)
                                {
                                    served = true;
                                }

                                // 首 token 口径：引擎入口到首个非空可见正文增量；整轮只记一次
                                if (!firstTokenRecorded)
                                {
                                    AiChatMetrics.OnFirstToken(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
                                        plan.Model.ModelKey, plan.DegradedFrom is not null);
                                    firstTokenRecorded = true;
                                }
                            }

                            break;

                        case AiModelUsage usage:
                            tokens = TokenUsage.Add(tokens, usage);
                            break;
                    }

                    bool hasNext;
                    try
                    {
                        hasNext = await events.MoveNextAsync().ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (IsPushStopCancellation(plan, ct))
                    {
                        // immediate 停止打断在途流：保留已流式产物并按分级停止语义收口
                        pushStopRequested = true;
                        break;
                    }

                    if (!hasNext)
                    {
                        break;
                    }
                }
            }

            // 分级停止：保留已流式产出的部分产物，冻结正文并结束本轮（graceful / immediate 同帧）
            if (pushStopRequested)
            {
                var stopTail = mask.Flush();
                if (stopTail.Length > 0)
                {
                    answer.Append(stopTail);
                    await sink.OnTextDeltaAsync(plan, stopTail, ct);
                    served = true;
                }

                var stopReasoningTail = reasoningMask.Flush();
                if (stopReasoningTail.Length > 0)
                {
                    reasoning.Append(stopReasoningTail);
                    await sink.OnReasoningDeltaAsync(plan, stopReasoningTail, ct);
                }

                completed = true;
                quotaSettled = served;
                if (!preparation.Preview)
                {
                    appended = await AppendIfNeededAsync(plan, answer.ToString(), tokens, plan.DegradedFrom,
                        startedAt, finalizer.PersistableReasoning(reasoning.ToString()));
                }

                turnAppended = true;
                if (plan.AttemptScope.Sink is { } stoppedSink)
                {
                    await stoppedSink.OnPhaseAsync(plan, AiChatStreamPhases.Stopped, PushStoppedReply, null, ct);
                }

                var stoppedCompletedAt = timeProvider.GetUtcNow().UtcDateTime;
                var stoppedReply = BuildReply(plan, answer.ToString(),
                    finalizer.PersistableReasoning(reasoning.ToString()), recommendations: [], tokens,
                    assistantSeq: appended?.AssistantSeq, completedAt: stoppedCompletedAt,
                    durationMs: DurationMs(startedAt));
                await sink.OnCompletedAsync(plan, stoppedReply, ct);
                return (stoppedReply, tokens);
            }

            // Agentic 严格无命中：终帧判定，丢弃已流式输出的半句通用内容并整体替换为预设话术
            if (IsAgenticStrictNoHit(plan))
            {
                var strictVisible = await finalizer.MaskAsync(ResolveStrictNoHitReply(plan), ct);
                if (answer.Length > 0)
                {
                    answer.Clear();
                    await sink.OnAnswerFinalAsync(plan, strictVisible, ct);
                }

                if (!preparation.Preview)
                {
                    await AppendIfNeededAsync(plan, strictVisible, tokens, plan.DegradedFrom, startedAt);
                    await WriteUsageIfNeededAsync(plan, success: true, stream: true, startedAt, tokens,
                        plan.DegradedFrom);
                }

                usageRecorded = true;
                noHitAppended = true;
                completed = true;
                quotaSettled = strictVisible.Length > 0;
                served = quotaSettled;

                await middlewarePipeline.AfterAgentAsync(plan.AttemptScope,
                    new AiTurnAgentOutcome(true, strictVisible, Reasoning: null,
                        tokens.Input, tokens.Output, Error: null), ct);
                await sink.OnNoHitAsync(plan, strictVisible, ct);
                var noHitReply = BuildReply(plan, strictVisible, reasoning: null, recommendations: [], tokens);
                await sink.OnCompletedAsync(plan, noHitReply, ct);
                return (noHitReply, tokens);
            }

            var tail = mask.Flush();
            if (tail.Length > 0)
            {
                answer.Append(tail);
                await sink.OnTextDeltaAsync(plan, tail, ct);
                if (!ct.IsCancellationRequested)
                {
                    served = true;
                }

                if (!firstTokenRecorded)
                {
                    AiChatMetrics.OnFirstToken(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
                        plan.Model.ModelKey, plan.DegradedFrom is not null);
                    firstTokenRecorded = true;
                }
            }

            var reasoningTail = reasoningMask.Flush();
            if (reasoningTail.Length > 0)
            {
                reasoning.Append(reasoningTail);
                await sink.OnReasoningDeltaAsync(plan, reasoningTail, ct);
            }

            completed = true;

            if (string.IsNullOrWhiteSpace(answer.ToString())
                && plan.AttemptScope.Synthesis is { Enabled: true }
                && ShouldAttemptSynthesis(served, pushStopRequested, modelError: null, ct))
            {
                if (await TrySynthesizeAnswerAsync(plan, ct) is { } synthesis)
                {
                    AiChatMetrics.OnFinalizeSynth("success");
                    var synthesizedVisible = mask.Push(synthesis.Answer) + mask.Flush();
                    answer.Append(synthesizedVisible);
                    if (synthesizedVisible.Length > 0)
                    {
                        await sink.OnTextDeltaAsync(plan, synthesizedVisible, ct);
                        served = true;
                        if (!firstTokenRecorded)
                        {
                            AiChatMetrics.OnFirstToken(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
                                synthesis.Model.ModelKey, plan.DegradedFrom is not null);
                            firstTokenRecorded = true;
                        }
                    }

                    tokens = new TokenUsage(tokens.Input + synthesis.InputTokens,
                        tokens.Output + synthesis.OutputTokens);
                    plan = plan with { Model = synthesis.Model };
                }
                else
                {
                    AiChatMetrics.OnFinalizeSynth("failed");
                    var failedVisible = await finalizer.MaskAsync(SynthesisFailedFallbackReply, ct);
                    answer.Append(failedVisible);
                    if (failedVisible.Length > 0)
                    {
                        await sink.OnTextDeltaAsync(plan, failedVisible, ct);
                        served = true;
                    }
                }
            }

            var persistedReasoningTail = finalizer.PersistableReasoning(reasoning.ToString());
            var (boundPlan, boundText) = await BindCitationsSharedAsync(plan, answer.ToString(), ct);
            if (!string.Equals(boundText, answer.ToString(), StringComparison.Ordinal))
            {
                answer.Clear();
                answer.Append(boundText);
                await sink.OnAnswerFinalAsync(plan, boundText, ct);
            }

            plan = boundPlan;
            if (plan.Preparation.Citations.Count > 0)
            {
                await sink.OnCitationsAsync(plan, plan.Preparation.Citations, ct);
            }

            var recommendations = await RecommendSharedAsync(plan, answer.ToString(), sink, ct);

            // 先落库拿到本轮助手 seq，再构建回复并下发 done 帧
            if (!preparation.Preview)
            {
                appended = await AppendIfNeededAsync(plan, answer.ToString(), tokens, plan.DegradedFrom,
                    startedAt, persistedReasoningTail);
            }

            turnAppended = true;
            var completedAt = timeProvider.GetUtcNow().UtcDateTime;
            var finalAnswer = await middlewarePipeline.AfterAgentAsync(plan.AttemptScope,
                new AiTurnAgentOutcome(true, answer.ToString(),
                    persistedReasoningTail, tokens.Input, tokens.Output,
                    Error: null), ct);
            var reply = BuildReply(plan, finalAnswer.Success ? finalAnswer.Answer : answer.ToString(),
                persistedReasoningTail,
                recommendations, tokens, traces,
                assistantSeq: appended?.AssistantSeq, completedAt: completedAt,
                durationMs: DurationMs(startedAt));
            await sink.OnCompletedAsync(plan, reply, ct);
            return (reply, tokens);
        }
        finally
        {
            await CompletePushQuietlyAsync(plan);
            await DisposeEnumeratorQuietlyAsync(events);
            await DisposeEnumeratorQuietlyAsync(raw);

            if (serviceAttempted && !preparation.Preview)
            {
                // 主路径已先落库；此处只兜底「未完成即退出」的部分产出（失败/取消）
                if (!noHitAppended && !turnAppended)
                {
                    await AppendIfNeededAsync(plan, answer.ToString(), tokens, plan.DegradedFrom, startedAt,
                        finalizer.PersistableReasoning(reasoning.ToString()));
                }

                if (!usageRecorded)
                {
                    await WriteUsageIfNeededAsync(plan, completed, stream: true, startedAt, tokens,
                        plan.DegradedFrom);
                }
            }

            if (preparation is null)
            {
                // 准备阶段失败（如 AI 未启用）：尚无轮次级配额与用量可收尾
            }
            else if (preparation.Preview)
            {
                // 预览轮次不占配额、不落库、不结算
            }
            else if (!quotaSettled && !served)
            {
                await ReleaseQuietlyAsync(reservations, CancellationToken.None);
            }
            else
            {
                await ledger.CommitOutputAsync(plan.Model.ModelKey, tokens.Output, CancellationToken.None);
            }
        }
    }

    /// <summary>
    /// Agentic 严格无命中判定：agentic 模式 + StrictNoHit=true + 检索账本零条。
    /// 必须在终帧执行——准备阶段不检索，无法预知是否会命中。
    /// </summary>
    private static bool IsAgenticStrictNoHit(AiTurnAttemptPlan plan)
        => string.Equals(plan.Preparation.RetrievalMode, AiRetrievalModes.Agentic, StringComparison.Ordinal)
           && plan.Scope.Config.StrictNoHit
           && plan.AttemptScope.Retrieval.Snapshot().Count == 0;

    /// <summary>严格无命中话术：自定义优先，其次按作用域选择知识库/通用文案（与 prefetch 同口径）。</summary>
    private static string ResolveStrictNoHitReply(AiTurnAttemptPlan plan)
        => AiKnowledgeAugmenter.ResolveNoHitReply(plan.Scope.Config, plan.Scope);

    /// <summary>由工具名解析子智能体展示名（agent_{id}）；非子智能体工具或本轮未挂载返回 null。</summary>
    private static string? ResolveSubAgentName(AiTurnAttemptPlan plan, string toolName)
    {
        const string prefix = "agent_";
        if (!toolName.StartsWith(prefix, StringComparison.Ordinal)
            || !plan.AttemptScope.SubAgentNames.TryGetValue(
                long.TryParse(toolName[prefix.Length..], out var agentId) ? agentId : 0, out var name))
        {
            return null;
        }

        return name;
    }

    /// <summary>
    /// 工具调用阶段文案：导航类工具给出可辨识的检索阶段（浏览目录/关系扩展/全文定位），
    /// 其余工具维持既有「正在调用「展示名」」口径。
    /// </summary>
    private static string ResolveToolPhaseText(string? subAgentName, string toolName, string display)
    {
        if (subAgentName is not null)
        {
            return $"正在调用子智能体「{display}」";
        }

        if (string.Equals(toolName, AiRetrievalToolNames.NavigateTree, StringComparison.Ordinal))
        {
            return "正在浏览文档目录";
        }

        if (string.Equals(toolName, AiRetrievalToolNames.GraphExplore, StringComparison.Ordinal))
        {
            return "正在遍历知识图谱";
        }

        if (string.Equals(toolName, AiRetrievalToolNames.TraverseOntology, StringComparison.Ordinal))
        {
            return "正在检索知识本体";
        }

        if (string.Equals(toolName, AiRetrievalToolNames.GrepChunks, StringComparison.Ordinal))
        {
            return "正在定位关键词";
        }

        if (string.Equals(toolName, AiRetrievalToolNames.SearchMetadata, StringComparison.Ordinal))
        {
            return "正在筛选元数据";
        }

        return $"正在调用「{display}」";
    }

    /// <summary>顶层请求只初始化一次自动运行预算；子轮复用同一作用域实例，不重置已消耗计数。</summary>
    private static void BeginAutoRunBudget(AiChatRequest request, AiTurnAttemptPlan plan)
    {
        if (request.AutoRun is { } autoRun && plan.AttemptScope.AutoRun is { } budget && !budget.IsActive)
        {
            budget.Begin(autoRun.RunKey, Math.Max(1, autoRun.MaxTurns ?? 1));
        }
    }

    /// <summary>
    /// 构建聚合回复：引用恒为集合（空命中回传空列表），推荐为空列表时回落 null。
    /// <paramref name="assistantSeq"/> 仅在本轮已落库时携带（done 帧与即时反馈共用同一口径）。
    /// </summary>
    private static AiChatReply BuildReply(AiTurnAttemptPlan plan, string content, string? reasoning,
        IReadOnlyList<string> recommendations, TokenUsage tokens,
        IReadOnlyList<AiToolCallTrace>? traces = null, int? assistantSeq = null,
        DateTime? completedAt = null, int? durationMs = null)
    {
        var reply = new AiChatReply(plan.Preparation.SessionId, content, plan.Model.ModelName, plan.Model.ModelKey,
            plan.DegradedFrom, plan.Preparation.Citations, reasoning,
            recommendations.Count > 0 ? recommendations : null, plan.EffectiveParameters,
            InputTokens: tokens.Input, OutputTokens: tokens.Output,
            AssistantSeq: assistantSeq, CompletedAt: completedAt, DurationMs: durationMs,
            PushRunId: plan.AttemptScope.Push?.RunId);
        if (plan.Preparation.AutoRun is null)
        {
            return reply;
        }

        var budget = plan.AttemptScope.AutoRun;
        return reply with
        {
            ToolCalls = budget?.Calls ?? 0,
            BudgetExceeded = budget?.Exceeded ?? false,
            ToolCallTraces = traces is { Count: > 0 } ? traces : null
        };
    }

    /// <summary>
    /// 落库轮次：空正文由端口短路（返回 null），子轮标记随计划传入。
    /// 返回本轮助手消息 seq；未登录/跳过/持久化失败时为 null（done 帧不带反馈定位信息）。
    /// </summary>
    private Task<AiChatTurnWriteResult?> AppendIfNeededAsync(AiTurnAttemptPlan plan, string assistantContent,
        TokenUsage tokens, string? degradedFrom, long startedAt, string? reasoning = null)
        => recorder.AppendTurnAsync(new AiTurnAppend(
            plan.Preparation.SessionId,
            plan.Model.ModelKey,
            plan.Preparation.UserContent,
            plan.Preparation.AttachmentsJson,
            assistantContent,
            degradedFrom,
            tokens.Input,
            tokens.Output,
            DurationMs(startedAt),
            plan.Preparation.Agent.AgentId,
            plan.Preparation.Agent.AgentVersionId,
            plan.Preparation.Citations,
            plan.Scope.Kind,
            plan.Scope.ScopeId,
            reasoning,
            plan.Call.IsSubAgentThread,
            plan.Preparation.AutoRun is not null,
            plan.ContextBreakdownJson),
            CancellationToken.None);

    private Task WriteUsageIfNeededAsync(AiTurnAttemptPlan plan, bool success, bool stream, long startedAt,
        TokenUsage tokens, string? degradedFrom)
        => usageWriter.WriteAsync(plan, success, stream, startedAt, tokens.Input, tokens.Output, degradedFrom,
            CancellationToken.None);

    private static int DurationMs(long startedAt)
        => Math.Max(0, (int)Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);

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

    private async ValueTask DisposeEnumeratorQuietlyAsync(IAsyncDisposable? enumerator)
    {
        if (enumerator is null)
        {
            return;
        }

        try
        {
            await enumerator.DisposeAsync();
        }
        catch (Exception ex)
        {
            Log.LogStreamDisposeFailed(logger, ex);
        }
    }

    /// <summary>分级停止的对外文案（保留部分产物并结束本轮）。</summary>
    private const string PushStoppedReply = "已按你的要求停止本轮运行";

    /// <summary>
    /// 绑定当前异步流上的 Push 运行句柄：仅长任务/自动运行轮次存在，
    /// 未启用时直接跳过，交互短问答不进入该路径。
    /// </summary>
    private static async Task BindPushContextAsync(AiTurnAttemptPlan plan, IAiTurnEventSink sink,
        CancellationToken ct)
    {
        // 子智能体与父轮共享同一异步流环境：必须显式排除，否则会把父运行句柄串进子轮计划
        if (plan.Call.IsSubAgentThread)
        {
            return;
        }

        // 句柄由规划阶段随准备结果冻结，不在异步流之间隐式传递（AsyncLocal 跨 await 边界不向上传播）
        var handle = plan.AttemptScope.Push;
        if (handle is null)
        {
            return;
        }

        plan.AttemptScope.Push = handle;
        plan.AttemptScope.Sink = sink;
        await handle.MarkActiveAsync(ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 本轮收尾归位 Push 运行：仅顶层轮次绑定过句柄时执行；子轮不持有句柄，绝不在此结束父运行。
    /// 落库失败只告警——轮次产物已交付，运行行最迟由租约回收归位。
    /// </summary>
    private async Task CompletePushQuietlyAsync(AiTurnAttemptPlan? plan)
    {
        var handle = plan?.AttemptScope.Push;
        if (handle is null)
        {
            return;
        }

        try
        {
            await handle.CompleteAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.LogPushCompleteFailed(logger, ex, handle.RunId);
        }
    }

    /// <summary>构造纠偏注入指令：作为可信控制通道追加在历史之后，明确「以纠偏为准、不重复已完成步骤」。</summary>
    private static string BuildPushPreemptInstruction(string correction)
        => "【系统·运行纠偏】用户在本轮运行中提交了纠偏指令，请以其为准继续推进（历史保留，不要重复已完成的步骤）：\n"
           + correction;

    /// <summary>
    /// 是否为 Push immediate 停止导致的取消：请求令牌未取消而句柄取消源已触发。
    /// 仅用于把这类 OCE 与真实用户断开（请求令牌取消）区分开。
    /// </summary>
    private static bool IsPushStopCancellation(AiTurnAttemptPlan plan, CancellationToken ct)
        => !ct.IsCancellationRequested && plan.AttemptScope.Push?.IsImmediateStop == true;

    /// <summary>
    /// 把 Push 句柄的 immediate 取消源链接进本次步骤令牌：信号在模型/工具调用在途时到达也能即时中断。
    /// 无 Push 句柄或句柄尚未启用取消源时返回 null（直接用原令牌）。
    /// </summary>
    private static CancellationTokenSource? LinkPushStopCancellation(AiTurnAttemptScope scope,
        CancellationToken ct)
    {
        var stop = scope.Push?.ImmediateStopToken;
        return stop is { CanBeCanceled: true }
            ? CancellationTokenSource.CreateLinkedTokenSource(ct, stop.Value)
            : null;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 模型调用失败（modelKey={FailedModelKey}），降级至 {FallbackModelKey}")]
        public static partial void LogModelCallFailed(ILogger logger, Exception exception, string failedModelKey,
            string fallbackModelKey);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 流式首帧失败（modelKey={FailedModelKey}），降级至 {FallbackModelKey}")]
        public static partial void LogStreamFirstFrameFailed(ILogger logger, Exception exception,
            string failedModelKey, string fallbackModelKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 配额预扣归还失败，下一周期对账修正")]
        public static partial void LogQuotaReleaseFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 流式枚举器释放失败，忽略并继续收尾")]
        public static partial void LogStreamDisposeFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "子智能体{SubAgentId}调用失败，降级为可读文本")]
        public static partial void LogSubAgentInvokeFailed(ILogger logger, Exception exception, long subAgentId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Push 运行收尾归位失败（runId={RunId}），由租约回收兜底")]
        public static partial void LogPushCompleteFailed(ILogger logger, Exception exception, long runId);
    }
}
