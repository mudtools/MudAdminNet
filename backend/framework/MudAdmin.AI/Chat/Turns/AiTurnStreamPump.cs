using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>流式轮次可变状态：正文/思考累积、掩码滑窗、用量与收尾标记，供泵与各收尾策略共享。</summary>
internal sealed class AiTurnStreamState(
    AiTurnPreparation preparation,
    AiTurnAttemptPlan firstPlan,
    IAiTurnEventSink sink,
    List<AiQuotaReservation> reservations,
    List<string> degradedChain,
    IAiStreamingMask mask,
    IAiStreamingMask reasoningMask,
    long startedAt)
{
    public AiTurnPreparation Preparation { get; set; } = preparation;
    public AiTurnAttemptPlan Plan { get; set; } = firstPlan;
    public IAiTurnEventSink Sink { get; } = sink;
    public List<AiQuotaReservation> Reservations { get; } = reservations;
    public List<string> DegradedChain { get; } = degradedChain;
    public IAiStreamingMask Mask { get; set; } = mask;
    public IAiStreamingMask ReasoningMask { get; set; } = reasoningMask;
    public long StartedAt { get; } = startedAt;
    public StringBuilder Answer { get; } = new();
    public StringBuilder Reasoning { get; } = new();
    public TokenUsage Tokens { get; set; }
    public bool ServiceAttempted { get; set; }
    public bool Served { get; set; }
    public bool Completed { get; set; }
    public bool UsageRecorded { get; set; }
    public bool TurnAppended { get; set; }
    public bool NoHitAppended { get; set; }
    public bool QuotaSettled { get; set; }
    public bool FirstTokenRecorded { get; set; }
    public AiChatTurnWriteResult? Appended { get; set; }
    public List<AiToolCallTrace>? Traces { get; set; }

    public Dictionary<string, ToolCallSlot> ToolCalls { get; } =
        new(StringComparer.Ordinal);

    /// <summary>首 token 口径：入口到首个非空可见正文增量；整轮只记一次。</summary>
    public void MarkFirstToken()
    {
        if (!FirstTokenRecorded)
        {
            AiChatMetrics.OnFirstToken(Stopwatch.GetElapsedTime(StartedAt).TotalMilliseconds,
                Plan.Model.ModelKey, Plan.DegradedFrom is not null);
            FirstTokenRecorded = true;
        }
    }

    /// <summary>单次工具调用的流内轨迹槽位（展示名、真实工具名、起始时间戳、子智能体名）。</summary>
    public sealed record ToolCallSlot(string Display, string ToolName, long Started, string? SubAgentName);
}

/// <summary>
/// 流式轮次泵：承接流式事件循环（工具/思考/正文/用量分发）、分级停止、严格无命中、
/// 尾帧冲刷、终答合成、引用绑定、推荐与落库收尾。引擎只负责准备、短路分支与失败兜底。
/// </summary>
internal sealed partial class AiTurnStreamPump(
    IAiTurnPlanner planner,
    AiModelFallbackResolver fallbackResolver,
    AiTurnAnswerSequencer sequencer,
    IAiQuotaLedger ledger,
    TimeProvider timeProvider,
    ILogger<AiTurnStreamPump> logger)
{
    internal async Task<(AiChatReply Reply, TokenUsage Tokens)> RunAsync(AiTurnStreamState state,
        AiTurnCallContext call, IAiSubAgentInvoker invoker, CancellationToken ct)
    {
        if (await RunEventRoundsAsync(state, call, invoker, ct).ConfigureAwait(false))
        {
            return await CompleteStoppedAsync(state, ct).ConfigureAwait(false);
        }

        if (AiTurnAnswerSequencer.IsAgenticStrictNoHit(state.Plan))
        {
            return await CompleteStrictNoHitAsync(state, ct).ConfigureAwait(false);
        }

        return await CompleteNormalAsync(state, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 流式无命中/直返短路：正文过掩码滑窗后落库、终帧回调与 done 帧一次收口；
    /// 未命中返回 null，由调用方进入正常事件泵。
    /// </summary>
    internal async Task<(AiChatReply Reply, TokenUsage Tokens)?> TryShortcutAsync(AiTurnStreamState state,
        CancellationToken ct)
    {
        var shortcutText = state.Preparation.NoHitReply ?? state.Plan.DirectReply;
        if (shortcutText is null)
        {
            return null;
        }

        state.ServiceAttempted = true;
        var visible = state.Mask.Push(shortcutText) + state.Mask.Flush();
        if (!state.Preparation.Preview)
        {
            state.Appended = await sequencer.AppendIfNeededAsync(state.Plan, visible, state.Tokens,
                state.Plan.DegradedFrom, state.StartedAt).ConfigureAwait(false);
            await sequencer.WriteUsageIfNeededAsync(state.Plan, success: true, stream: true, state.StartedAt,
                state.Tokens, state.Plan.DegradedFrom).ConfigureAwait(false);
        }

        state.UsageRecorded = true;
        state.Completed = true;
        state.NoHitAppended = state.Preparation.NoHitReply is not null;
        state.TurnAppended = true;
        state.Served = visible.Length > 0;
        state.QuotaSettled = state.Served;

        await sequencer.AfterSuccessAsync(state.Plan.AttemptScope, visible, reasoning: null, state.Tokens, ct)
            .ConfigureAwait(false);
        if (state.Preparation.NoHitReply is not null)
        {
            await state.Sink.OnNoHitAsync(state.Plan, visible, ct).ConfigureAwait(false);
        }
        else if (visible.Length > 0)
        {
            // 直返表命中仍需把正文作为增量帧下发，否则输出端只能看到 done 帧
            await state.Sink.OnTextDeltaAsync(state.Plan, visible, ct).ConfigureAwait(false);
        }

        var completedAt = timeProvider.GetUtcNow().UtcDateTime;
        var reply = AiTurnAnswerSequencer.BuildReply(state.Plan, visible, reasoning: null,
            recommendations: [], state.Tokens, assistantSeq: state.Appended?.AssistantSeq,
            completedAt: completedAt, durationMs: AiTurnAnswerSequencer.DurationMs(state.StartedAt));
        await state.Sink.OnCompletedAsync(state.Plan, reply, ct).ConfigureAwait(false);
        return (reply, state.Tokens);
    }

    /// <summary>按轮次开流并消费事件，返回是否由 Push 分级停止终止。</summary>
    private async Task<bool> RunEventRoundsAsync(AiTurnStreamState state, AiTurnCallContext call,
        IAiSubAgentInvoker invoker, CancellationToken ct)
    {
        var pushStepCompleted = false;
        IAsyncEnumerator<AiModelStreamEvent>? events = null;
        IAsyncDisposable? raw = null;
        try
        {
            while (true)
            {
                // Push 安全边界：流已开启时信号在「下一次开流之前」消费，避免破坏在途事件枚举
                var (boundaryPlan, stopRequested) = await AiTurnPushCoordinator.ConsumeBoundaryAsync(
                    state.Plan, pushStepCompleted, ct).ConfigureAwait(false);
                state.Plan = boundaryPlan;
                if (stopRequested)
                {
                    return true;
                }

                pushStepCompleted = true;

                AiModelStreamSession session;
                try
                {
                    // immediate 停止必须能中断在途调用：流首帧前同样受句柄取消源约束
                    using var pushStopCancellation =
                        AiTurnPushCoordinator.LinkStopCancellation(state.Plan.AttemptScope, ct);
                    session = await sequencer.OpenStreamAsync(state.Plan.AttemptScope, state.Plan,
                        pushStopCancellation?.Token ?? ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (AiTurnPushCoordinator.IsPushStopCancellation(state.Plan, ct))
                {
                    return true;
                }

                raw = session.RawEnumerator;
                if (session.Exception is null)
                {
                    events = session.Enumerator;
                    break;
                }

                var fallback = await fallbackResolver.ResolveAsync(state.Plan.Model, ct).ConfigureAwait(false);
                if (fallback is null)
                {
                    ExceptionDispatchInfo.Capture(session.Exception).Throw();
                }

                Log.LogStreamFirstFrameFailed(logger, session.Exception, state.Plan.Model.ModelKey, fallback.ModelKey);
                state.DegradedChain.Add(state.Plan.Model.ModelKey);

                if (!state.Preparation.Preview)
                {
                    await ReleaseQuietlyAsync(state.Reservations, ct).ConfigureAwait(false);
                    state.Reservations.Clear();
                }

                state.Plan = await planner.PrepareFallbackAsync(state.Preparation, fallback, call, invoker, ct)
                    .ConfigureAwait(false);
                state.Plan = state.Plan with
                {
                    DegradedFrom = AiTurnEngine.BuildDegradedChain(state.DegradedChain, state.Plan.Model.ModelKey)
                };
                // 降级重投重建了尝试作用域：重新绑定 Push 句柄/输出端，否则本轮丢失纠偏与停止能力
                await AiTurnPushCoordinator.BindAsync(state.Plan, state.Sink, ct).ConfigureAwait(false);
                if (!state.Preparation.Preview)
                {
                    state.Reservations.Add(await ledger.ReserveAsync(state.Plan, ct).ConfigureAwait(false));
                }
            }

            await PumpSingleRoundAsync(state, events!, ct).ConfigureAwait(false);
            return false;
        }
        finally
        {
            await DisposeEnumeratorQuietlyAsync(events).ConfigureAwait(false);
            await DisposeEnumeratorQuietlyAsync(raw).ConfigureAwait(false);
        }
    }

    /// <summary>消费一轮完整事件流直到结束或 immediate 停止打断。</summary>
    private async Task PumpSingleRoundAsync(AiTurnStreamState state,
        IAsyncEnumerator<AiModelStreamEvent> events, CancellationToken ct)
    {
        while (true)
        {
            // 输出重写：归一化事件进入引擎事件循环前统一过中间件（默认恒等）
            var modelEvent = await sequencer.RewriteEventAsync(state.Plan.AttemptScope, events.Current, ct)
                .ConfigureAwait(false);
            switch (modelEvent)
            {
                case AiModelToolStarted started:
                    await ConsumeToolStartedAsync(state, started, ct).ConfigureAwait(false);
                    break;

                case AiModelToolCompleted completedTool:
                    await ConsumeToolCompletedAsync(state, completedTool, ct).ConfigureAwait(false);
                    break;

                case AiModelReasoningDelta reasoningDelta:
                    var visibleReasoning = state.ReasoningMask.Push(reasoningDelta.Text);
                    if (visibleReasoning.Length > 0)
                    {
                        state.Reasoning.Append(visibleReasoning);
                        await state.Sink.OnReasoningDeltaAsync(state.Plan, visibleReasoning, ct).ConfigureAwait(false);
                    }

                    break;

                case AiModelTextDelta textDelta:
                    // 增量过滑窗，可能返回空串（仍在词边界窗口内）
                    var text = state.Mask.Push(textDelta.Text);
                    if (text.Length > 0)
                    {
                        state.Answer.Append(text);
                        await state.Sink.OnTextDeltaAsync(state.Plan, text, ct).ConfigureAwait(false);
                        // 只有真正交付到输出端且未被取消的帧才算已服务
                        if (!ct.IsCancellationRequested)
                        {
                            state.Served = true;
                        }

                        state.MarkFirstToken();
                    }

                    break;

                case AiModelUsage usage:
                    state.Tokens = TokenUsage.Add(state.Tokens, usage);
                    break;
            }

            bool hasNext;
            try
            {
                hasNext = await events.MoveNextAsync().ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (AiTurnPushCoordinator.IsPushStopCancellation(state.Plan, ct))
            {
                // immediate 停止打断在途流：保留已流式产物并按分级停止语义收口
                return;
            }

            if (!hasNext)
            {
                return;
            }
        }
    }

    private static async Task ConsumeToolStartedAsync(AiTurnStreamState state, AiModelToolStarted started,
        CancellationToken ct)
    {
        var subAgentName = ResolveSubAgentName(state.Plan, started.ToolName);
        var display = subAgentName ?? AiToolDisplayNames.Resolve(started.ToolName);
        state.ToolCalls[started.CallId] = new AiTurnStreamState.ToolCallSlot(display, started.ToolName,
            Stopwatch.GetTimestamp(), subAgentName);
        await state.Sink.OnPhaseAsync(state.Plan, "tool_call",
            ResolveToolPhaseText(subAgentName, started.ToolName, display), null, ct).ConfigureAwait(false);
    }

    private static async Task ConsumeToolCompletedAsync(AiTurnStreamState state, AiModelToolCompleted completedTool,
        CancellationToken ct)
    {
        var slot = state.ToolCalls.Remove(completedTool.CallId, out var toolSlot)
            ? toolSlot
            : new AiTurnStreamState.ToolCallSlot("工具", string.Empty, 0L, null);
        var elapsed = slot.Started > 0 ? Stopwatch.GetElapsedTime(slot.Started).TotalMilliseconds : 0;

        AiSubAgentCallInfo? subAgentInfo = null;
        if (slot.SubAgentName is not null
            && state.Plan.AttemptScope.SubContext?.Invocations.TryDequeue(out var invocation) == true)
        {
            subAgentInfo = invocation with { DurationMs = Math.Max(invocation.DurationMs, elapsed) };
        }

        var phaseText = subAgentInfo is { } info
            ? $"已调用子智能体「{info.Name}」（{Math.Max(0, (int)info.DurationMs)}ms · "
                + $"{info.InputTokens}/{info.OutputTokens} token）"
            : $"{slot.Display}完成（{Math.Max(0, (int)elapsed)}ms）";
        await state.Sink.OnPhaseAsync(state.Plan, "tool_result", phaseText, subAgentInfo, ct).ConfigureAwait(false);

        if (state.Plan.Preparation.AutoRun is not null)
        {
            state.Traces ??= [];
            state.Traces.Add(new AiToolCallTrace(slot.ToolName, ResultSummary: null,
                DurationMs: Math.Max(0, (int)elapsed)));
        }

        if (state.Plan.AttemptScope.ToolScope.Proposals.TakePending() is { } pending)
        {
            await state.Sink.OnPendingActionAsync(state.Plan, pending, ct).ConfigureAwait(false);
        }
    }

    /// <summary>分级停止：保留已流式产物，冻结正文并结束本轮（graceful / immediate 同帧）。</summary>
    private async Task<(AiChatReply Reply, TokenUsage Tokens)> CompleteStoppedAsync(AiTurnStreamState state,
        CancellationToken ct)
    {
        await FlushTailAsync(state, ct).ConfigureAwait(false);
        state.Completed = true;

        AiChatTurnWriteResult? appended = null;
        if (!state.Preparation.Preview)
        {
            appended = await sequencer.AppendIfNeededAsync(state.Plan, state.Answer.ToString(), state.Tokens,
                state.Plan.DegradedFrom, state.StartedAt,
                sequencer.PersistableReasoning(state.Reasoning.ToString())).ConfigureAwait(false);
        }

        state.TurnAppended = true;
        if (state.Plan.AttemptScope.Sink is { } stoppedSink)
        {
            await stoppedSink.OnPhaseAsync(state.Plan, AiChatStreamPhases.Stopped,
                AiTurnPushCoordinator.PushStoppedReply, null, ct).ConfigureAwait(false);
        }

        var stoppedCompletedAt = timeProvider.GetUtcNow().UtcDateTime;
        var stoppedReply = AiTurnAnswerSequencer.BuildReply(state.Plan, state.Answer.ToString(),
            sequencer.PersistableReasoning(state.Reasoning.ToString()), recommendations: [], state.Tokens,
            assistantSeq: appended?.AssistantSeq, completedAt: stoppedCompletedAt,
            durationMs: AiTurnAnswerSequencer.DurationMs(state.StartedAt));
        await state.Sink.OnCompletedAsync(state.Plan, stoppedReply, ct).ConfigureAwait(false);
        return (stoppedReply, state.Tokens);
    }

    /// <summary>Agentic 严格无命中：丢弃半句通用内容并整体替换为预设话术。</summary>
    private async Task<(AiChatReply Reply, TokenUsage Tokens)> CompleteStrictNoHitAsync(AiTurnStreamState state,
        CancellationToken ct)
    {
        var strictVisible = await sequencer.MaskAsync(
            AiTurnAnswerSequencer.ResolveStrictNoHitReply(state.Plan), ct).ConfigureAwait(false);
        if (state.Answer.Length > 0)
        {
            state.Answer.Clear();
            await state.Sink.OnAnswerFinalAsync(state.Plan, strictVisible, ct).ConfigureAwait(false);
        }

        if (!state.Preparation.Preview)
        {
            await sequencer.AppendIfNeededAsync(state.Plan, strictVisible, state.Tokens,
                state.Plan.DegradedFrom, state.StartedAt).ConfigureAwait(false);
            await sequencer.WriteUsageIfNeededAsync(state.Plan, success: true, stream: true, state.StartedAt,
                state.Tokens, state.Plan.DegradedFrom).ConfigureAwait(false);
        }

        state.UsageRecorded = true;
        state.NoHitAppended = true;
        state.Completed = true;
        state.Served = strictVisible.Length > 0;

        await sequencer.AfterSuccessAsync(state.Plan.AttemptScope, strictVisible, reasoning: null, state.Tokens, ct)
            .ConfigureAwait(false);
        await state.Sink.OnNoHitAsync(state.Plan, strictVisible, ct).ConfigureAwait(false);
        var noHitReply = AiTurnAnswerSequencer.BuildReply(state.Plan, strictVisible, reasoning: null,
            recommendations: [], state.Tokens);
        await state.Sink.OnCompletedAsync(state.Plan, noHitReply, ct).ConfigureAwait(false);
        return (noHitReply, state.Tokens);
    }

    /// <summary>正常收尾：尾帧冲刷、终答合成、引用绑定、推荐、落库与 done 帧。</summary>
    private async Task<(AiChatReply Reply, TokenUsage Tokens)> CompleteNormalAsync(AiTurnStreamState state,
        CancellationToken ct)
    {
        await FlushTailAsync(state, ct).ConfigureAwait(false);
        state.Completed = true;

        if (string.IsNullOrWhiteSpace(state.Answer.ToString())
            && state.Plan.AttemptScope.Synthesis is { Enabled: true }
            && AiTurnAnswerSequencer.ShouldAttemptSynthesis(state.Served, pushStopped: false, ct))
        {
            await SynthesizeTailAsync(state, ct).ConfigureAwait(false);
        }

        var persistedReasoningTail = sequencer.PersistableReasoning(state.Reasoning.ToString());
        var (boundPlan, boundText) = await sequencer.BindCitationsAsync(state.Plan, state.Answer.ToString(), ct)
            .ConfigureAwait(false);
        if (!string.Equals(boundText, state.Answer.ToString(), StringComparison.Ordinal))
        {
            state.Answer.Clear();
            state.Answer.Append(boundText);
            await state.Sink.OnAnswerFinalAsync(state.Plan, boundText, ct).ConfigureAwait(false);
        }

        state.Plan = boundPlan;
        if (state.Plan.Preparation.Citations.Count > 0)
        {
            await state.Sink.OnCitationsAsync(state.Plan, state.Plan.Preparation.Citations, ct).ConfigureAwait(false);
        }

        var recommendations = await sequencer.RecommendAsync(state.Plan, state.Answer.ToString(), state.Sink, ct)
            .ConfigureAwait(false);

        // 先落库拿到本轮助手 seq，再构建回复并下发 done 帧
        AiChatTurnWriteResult? appended = null;
        if (!state.Preparation.Preview)
        {
            appended = await sequencer.AppendIfNeededAsync(state.Plan, state.Answer.ToString(), state.Tokens,
                state.Plan.DegradedFrom, state.StartedAt, persistedReasoningTail).ConfigureAwait(false);
        }

        state.TurnAppended = true;
        var completedAt = timeProvider.GetUtcNow().UtcDateTime;
        var finalAnswer = await sequencer.AfterSuccessAsync(state.Plan.AttemptScope, state.Answer.ToString(),
            persistedReasoningTail, state.Tokens, ct).ConfigureAwait(false);
        var reply = AiTurnAnswerSequencer.BuildReply(state.Plan,
            finalAnswer.Success ? finalAnswer.Answer : state.Answer.ToString(), persistedReasoningTail,
            recommendations, state.Tokens, state.Traces,
            assistantSeq: appended?.AssistantSeq, completedAt: completedAt,
            durationMs: AiTurnAnswerSequencer.DurationMs(state.StartedAt));
        await state.Sink.OnCompletedAsync(state.Plan, reply, ct).ConfigureAwait(false);
        return (reply, state.Tokens);
    }

    private static async Task FlushTailAsync(AiTurnStreamState state, CancellationToken ct)
    {
        var tail = state.Mask.Flush();
        if (tail.Length > 0)
        {
            state.Answer.Append(tail);
            await state.Sink.OnTextDeltaAsync(state.Plan, tail, ct).ConfigureAwait(false);
            if (!ct.IsCancellationRequested)
            {
                state.Served = true;
            }

            state.MarkFirstToken();
        }

        var reasoningTail = state.ReasoningMask.Flush();
        if (reasoningTail.Length > 0)
        {
            state.Reasoning.Append(reasoningTail);
            await state.Sink.OnReasoningDeltaAsync(state.Plan, reasoningTail, ct).ConfigureAwait(false);
        }
    }

    /// <summary>终答合成：成功时以合成模型替换计划模型并累加用量，失败时给可读兜底文案。</summary>
    private async Task SynthesizeTailAsync(AiTurnStreamState state, CancellationToken ct)
    {
        if (await sequencer.TrySynthesizeAnswerAsync(state.Plan, ct).ConfigureAwait(false) is { } synthesis)
        {
            AiChatMetrics.OnFinalizeSynth("success");
            var synthesizedVisible = state.Mask.Push(synthesis.Answer) + state.Mask.Flush();
            state.Answer.Append(synthesizedVisible);
            if (synthesizedVisible.Length > 0)
            {
                await state.Sink.OnTextDeltaAsync(state.Plan, synthesizedVisible, ct).ConfigureAwait(false);
                state.Served = true;
                state.MarkFirstToken();
            }

            state.Tokens = new TokenUsage(state.Tokens.Input + synthesis.InputTokens,
                state.Tokens.Output + synthesis.OutputTokens);
            state.Plan = state.Plan with { Model = synthesis.Model };
        }
        else
        {
            AiChatMetrics.OnFinalizeSynth("failed");
            var failedVisible = await sequencer.MaskAsync(AiTurnAnswerSequencer.SynthesisFailedFallbackReply, ct)
                .ConfigureAwait(false);
            state.Answer.Append(failedVisible);
            if (failedVisible.Length > 0)
            {
                await state.Sink.OnTextDeltaAsync(state.Plan, failedVisible, ct).ConfigureAwait(false);
                state.Served = true;
            }
        }
    }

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

    private async ValueTask ReleaseQuietlyAsync(IReadOnlyList<AiQuotaReservation> reservations,
        CancellationToken ct)
    {
        try
        {
            await ledger.ReleaseAsync(reservations, ct).ConfigureAwait(false);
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
            await enumerator.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.LogStreamDisposeFailed(logger, ex);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 流式首帧失败（modelKey={FailedModelKey}），降级至 {FallbackModelKey}")]
        public static partial void LogStreamFirstFrameFailed(ILogger logger, Exception exception,
            string failedModelKey, string fallbackModelKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 配额预扣归还失败，下一周期对账修正")]
        public static partial void LogQuotaReleaseFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 流式枚举器释放失败，忽略并继续收尾")]
        public static partial void LogStreamDisposeFailed(ILogger logger, Exception exception);
    }
}
