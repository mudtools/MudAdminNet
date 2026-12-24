using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.AI.Tools;
using MudAdmin.Application.Ai.Ports;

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
    AiAutoRunBudget autoRunBudget) : IAiSubAgentInvoker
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
            BeginAutoRunBudget(request);
            (var preparation, var firstPlan) = await planner.PrepareAsync(request, call, this, ct);
            plan = firstPlan;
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

                await sink.OnNoHitAsync(plan, visible, ct);
                var completedAt = timeProvider.GetUtcNow().UtcDateTime;
                var noHitReply = BuildReply(plan, visible, reasoning: null, recommendations: [], tokens,
                    assistantSeq: appended?.AssistantSeq, completedAt: completedAt,
                    durationMs: DurationMs(startedAt));
                await sink.OnCompletedAsync(plan, noHitReply, ct);
                success = true;
                return (noHitReply, tokens);
            }

            while (true)
            {
                AiModelRunResult result;
                try
                {
                    result = await runner.InvokeAsync(plan, ct);
                    tokens = new TokenUsage(result.InputTokens, result.OutputTokens);
                    traces = result.ToolCallTraces;
                    if (preparation.AutoRun is { } autoRun)
                    {
                        autoRun.PendingAction = plan.AttemptScope.ToolScope.Proposals.TakePending();
                    }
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

                    await sink.OnNoHitAsync(plan, strictVisible, ct);
                    var strictCompletedAt = timeProvider.GetUtcNow().UtcDateTime;
                    var strictReply = BuildReply(plan, strictVisible, reasoning: null, recommendations: [], tokens,
                        assistantSeq: appended?.AssistantSeq, completedAt: strictCompletedAt,
                        durationMs: DurationMs(startedAt));
                    await sink.OnCompletedAsync(plan, strictReply, ct);
                    success = true;
                    return (strictReply, tokens);
                }

                var (answer, citations) = await finalizer.FinalizeAnswerAsync(preparation, result.Answer, ct,
                    plan.AttemptScope.Retrieval);
                plan = plan with { Preparation = plan.Preparation with { Citations = citations } };

                var reasoning = await finalizer.MaskReasoningAsync(result.Reasoning, ct);
                if (!preparation.Preview)
                {
                    appended = await AppendIfNeededAsync(plan, answer, tokens, plan.DegradedFrom, startedAt,
                        finalizer.PersistableReasoning(reasoning));
                }

                var recommendations = await finalizer.RecommendAsync(preparation, plan.Model, answer, ct);
                if (!preparation.Preview)
                {
                    await WriteUsageIfNeededAsync(plan, success: true, stream: false, startedAt, tokens,
                        plan.DegradedFrom);
                    usageRecorded = true;
                }

                if (recommendations.Count > 0)
                {
                    await sink.OnRecommendationsAsync(plan, recommendations, ct);
                }

                var completedAt = timeProvider.GetUtcNow().UtcDateTime;
                var reply = BuildReply(plan, answer, finalizer.PersistableReasoning(reasoning),
                    recommendations, tokens, traces,
                    assistantSeq: appended?.AssistantSeq, completedAt: completedAt,
                    durationMs: DurationMs(startedAt));
                // 先置成功再回调输出端：sink 写失败不应把已服务的一轮改成「失败并归还预扣」
                success = true;
                await sink.OnCompletedAsync(plan, reply, ct);
                return (reply, tokens);
            }
        }
        finally
        {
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
            BeginAutoRunBudget(request);
            (preparation, var firstPlan) = await planner.PrepareAsync(request, call, this, ct);
            plan = firstPlan;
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

                await sink.OnNoHitAsync(plan, visible, ct);
                var noHitCompletedAt = timeProvider.GetUtcNow().UtcDateTime;
                var noHitReply = BuildReply(plan, visible, reasoning: null, recommendations: [], tokens,
                    assistantSeq: appended?.AssistantSeq, completedAt: noHitCompletedAt,
                    durationMs: DurationMs(startedAt));
                await sink.OnCompletedAsync(plan, noHitReply, ct);
                return (noHitReply, tokens);
            }

            serviceAttempted = true;
            while (true)
            {
                var session = await runner.OpenStreamAsync(plan, ct);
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
                if (!preparation.Preview)
                {
                    reservations.Add(await ledger.ReserveAsync(plan, ct));
                }
            }

            if (events is not null)
            {
                do
                {
                    switch (events.Current)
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
                }
                while (await events.MoveNextAsync().ConfigureAwait(false));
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

            // 引用绑定（F5.1）：流式增量无法回收，重写后下发整体重写帧，
            // done 帧携带过滤后的最终引用集；agentic 必须带本轮检索账本，否则引用会整体丢失。
            var (boundAnswer, citations) = await finalizer.FinalizeAnswerAsync(preparation, answer.ToString(), ct,
                plan.AttemptScope.Retrieval);
            if (!string.Equals(boundAnswer, answer.ToString(), StringComparison.Ordinal))
            {
                answer.Clear();
                answer.Append(boundAnswer);
                await sink.OnAnswerFinalAsync(plan, boundAnswer, ct);
            }

            plan = plan with { Preparation = plan.Preparation with { Citations = citations } };

            // 引用补帧：最终引用在结束帧之前单独下发（FR-E.1），让前端不必等 done 才刷新引用面板。
            // 无引用时不下发，避免给无召回轮次塞空帧；done 帧仍携带同一集合，旧客户端行为不变。
            if (citations.Count > 0)
            {
                await sink.OnCitationsAsync(plan, citations, ct);
            }

            var recommendations = await finalizer.RecommendAsync(preparation, plan.Model, answer.ToString(), ct);
            if (recommendations.Count > 0)
            {
                await sink.OnRecommendationsAsync(plan, recommendations, ct);
            }

            // 先落库拿到本轮助手 seq，再构建回复并下发 done 帧：
            // 反馈入口依赖 assistantSeq 定位当轮消息，done 帧必须携带真实值。
            if (!preparation.Preview)
            {
                appended = await AppendIfNeededAsync(plan, answer.ToString(), tokens, plan.DegradedFrom,
                    startedAt, finalizer.PersistableReasoning(reasoning.ToString()));
            }

            turnAppended = true;
            var completedAt = timeProvider.GetUtcNow().UtcDateTime;
            var reply = BuildReply(plan, answer.ToString(), finalizer.PersistableReasoning(reasoning.ToString()),
                recommendations, tokens, traces,
                assistantSeq: appended?.AssistantSeq, completedAt: completedAt,
                durationMs: DurationMs(startedAt));
            await sink.OnCompletedAsync(plan, reply, ct);
            return (reply, tokens);
        }
        finally
        {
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

        return $"正在调用「{display}」";
    }

    /// <summary>顶层请求只初始化一次自动运行预算；子轮复用同一作用域实例，不重置已消耗计数。</summary>
    private void BeginAutoRunBudget(AiChatRequest request)
    {
        if (request.AutoRun is { } autoRun && autoRunBudget is not null && !autoRunBudget.IsActive)
        {
            autoRunBudget.Begin(autoRun.RunKey, Math.Max(1, autoRun.MaxTurns ?? 1));
        }
    }

    /// <summary>
    /// 构建聚合回复：引用恒为集合（空命中回传空列表），推荐为空列表时回落 null。
    /// <paramref name="assistantSeq"/> 仅在本轮已落库时携带（done 帧与即时反馈共用同一口径）。
    /// </summary>
    private AiChatReply BuildReply(AiTurnAttemptPlan plan, string content, string? reasoning,
        IReadOnlyList<string> recommendations, TokenUsage tokens,
        IReadOnlyList<AiToolCallTrace>? traces = null, int? assistantSeq = null,
        DateTime? completedAt = null, int? durationMs = null)
    {
        var reply = new AiChatReply(plan.Preparation.SessionId, content, plan.Model.ModelName, plan.Model.ModelKey,
            plan.DegradedFrom, plan.Preparation.Citations, reasoning,
            recommendations.Count > 0 ? recommendations : null, plan.EffectiveParameters,
            InputTokens: tokens.Input, OutputTokens: tokens.Output,
            AssistantSeq: assistantSeq, CompletedAt: completedAt, DurationMs: durationMs);
        if (plan.Preparation.AutoRun is null)
        {
            return reply;
        }

        return reply with
        {
            ToolCalls = autoRunBudget?.Calls ?? 0,
            BudgetExceeded = autoRunBudget?.Exceeded ?? false,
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
    }
}
