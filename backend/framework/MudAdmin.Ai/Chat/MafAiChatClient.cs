using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text;

using Mediator;

using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Ai.Scheduling;
using MudAdmin.Ai.Workflow;
using MudAdmin.SharedKernel.Options;
using MudAdmin.Ai.Tools;

namespace MudAdmin.Ai;

/// <summary>
/// 基于 Microsoft Agent Framework 的聊天实现（docs/需求说明-05-AI.md）。
/// <para>每轮按 <c>modelKey</c> 解析模型，仅接受 1 条 user 消息，服务端会话库历史是唯一上下文；
/// 产出经 <c>AppendAiChatTurnCommand</c> 原子写两行，写失败只告警，中止且已有增量则保存部分。</para>
/// <para>配额按「用户 / 部门链 / 模型默认」三层解析出的次数与 token 双维度预扣，超限报业务错误且不降级；降级仅限首字节前的调用阶段失败，
/// 沿发布快照有序链逐跳重投；用量每轮一行写 <c>sys_ai_usage</c>，失败只告警。</para>
/// </summary>
public sealed partial class MafAiChatClient(
    IAiModelRegistry modelRegistry,
    IAiChatClientProvider clientProvider,
    AiToolCatalog toolCatalog,
    IAiChatSessionStore sessionStore,
    IAiUsageStore usageStore,
    IAiQuotaResolver quotaResolver,
    IAiQuotaReserver quotaReserver,
    IAiContentMasker contentMasker,
    IAiContextSummarizer summarizer,
    IAiAttachmentContentLoader attachmentLoader,
    IAiUserPreferenceStore preferenceStore,
    IAiAgentRuntimeReader agentRuntimeReader,
    ICurrentUser currentUser,
    ICurrentClientDomain clientDomain,
    IMediator mediator,
    TimeProvider timeProvider,
    IOptionsMonitor<AiOptions> options,
    ILoggerFactory loggerFactory,
    IKnowledgeRetriever? knowledgeRetriever = null,
    IQueryCondenser? queryCondenser = null,
    IQueryExpander? queryExpander = null,
    IOptionsMonitor<AiRagOptions>? ragOptions = null,
    IKnowledgeScopeResolver? knowledgeScopeResolver = null,
    IAiAgentMemoryRetriever? memoryRetriever = null,
    IAiQuestionRecommender? questionRecommender = null,
    AiDocumentToolService? documentToolService = null,
    WorkflowAiToolService? workflowToolService = null,
    SchedulingAiToolService? schedulingToolService = null,
    AiToolProposalState? proposalState = null,
    AiAutoRunBudget? autoRunBudget = null,
    IAiCitationBinder? citationBinder = null,
    IAiTokenCounter? tokenCounter = null,
    IAiPromptSlotProvider? promptSlotProvider = null,
    IIdGenerator? idGenerator = null,
    IAiSubAgentInvoker? subAgentInvoker = null) : IAiChatClient, IAiChatStreamClient
{
    /// <summary>单条消息最大字符数（入参上限，防止超长内容直接打爆上游上下文）</summary>
    private const int MaxMessageChars = 8000;

    /// <summary>入库正文截断标记</summary>
    private const string StoredTruncationMarker = "……（内容过长，已截断）";

    private const string DefaultNoHitReply = "未在已绑定知识库中找到相关内容，请补充资料或换一种问法。";
    private const string KnowledgeNoHitReply = "未在本知识库中找到相关内容，请补充资料或换一种问法。";
    private const string DegradedNoHitReply = "该知识库已停用，暂时无法检索；请联系管理员重新启用后再试。";
    private const string NoHitGuidance = "未在知识库中检索到相关内容。请基于通用知识回答；如果可用工具能帮助获取信息，请继续调用工具。";

    /// <summary>
    /// 引用规范：随注入片段进 prompt，要求模型用 <c>[ID:n]</c> 标注来源，返回前由 <c>IAiCitationBinder</c> 重写并校验可见性。
    /// internal 便于单元测试精确核算知识上下文字符预算。
    /// </summary>
    internal const string CitationPromptSpec =
        "引用规范：① 涉及数字、时间、因果、比较、定义、引语、预测或争议性结论必须标注来源；"
        + "② 列举类回答逐项标注；③ 每句最多 4 个引用；"
        + "④ 引用格式为 [ID:n]，n 为上方片段编号（如 [ID:1]）；"
        + "⑤ 只能引用上方注入的片段，不得引用未提供的资料，也不得编造编号。";

    private readonly ILogger _logger = loggerFactory.CreateLogger<MafAiChatClient>();

    public async Task<AiChatReply> ChatAsync(AiChatRequest request, CancellationToken ct = default)
    {
        if (IsPreview(request))
        {
            // 非流式没有可清理的落库路径，直接拒绝，避免“预览”变“真写”
            throw new DomainException("草稿预览仅支持流式对话");
        }
        // 轮次预算在顶层请求初始化一次：降级重投与子智能体调用都不得重置计数
        if (request.AutoRun is not null)
        {
            autoRunBudget?.Begin(request.AutoRun.RunKey, Math.Max(1, request.AutoRun.MaxTurns ?? 1));
        }

        var (reply, tokens) = await ChatCoreAsync(request, null, ct);
        return reply with
        {
            InputTokens = tokens.Input,
            OutputTokens = tokens.Output,
            ToolCalls = autoRunBudget?.Calls ?? 0,
            BudgetExceeded = autoRunBudget?.Exceeded ?? false,
            // 工具调用轨迹只在自动运行时产生（ChatCore 已按 AutoRun 判空），交互请求保持 null
            ToolCallTraces = reply.ToolCallTraces
        };
    }

    /// <summary>
    /// 子智能体调用：独立 threadId（不复用父会话历史）+ 父子轮归因；深度超限在此拒绝并返回可读业务错误。
    /// </summary>
    internal async Task<AiSubAgentResult> InvokeSubAgentAsync(AiPublishedAgent subAgent, string input,
        string threadId, AiSubAgentCallContext context, CancellationToken ct = default)
    {
        if (context.Depth > context.MaxReferenceDepth)
        {
            throw new AiChatException(AiChatErrorCodes.AgentDepthExceeded,
                $"子智能体引用深度超过上限（{context.MaxReferenceDepth} 层），已拒绝调用");
        }

        var (reply, tokens) = await ChatCoreAsync(
            new AiChatRequest(NormalizeThreadId(threadId),
                [new AiChatMessage("user", input)], AgentId: subAgent.AgentId,
                // 自动运行的写工具白名单对子智能体同样生效，否则子链路会绕开目录层收敛
                AutoRun: context.AutoRun,
                // 父链路处于草稿预览时子调用继承预览语义（不落库、不配额），仍按已发布快照执行
                PreviewAgentVersionId: context.Preview ? 0 : null),
            new MafTurnInfo(idGenerator?.NextId() ?? 0, context.ParentTurnId, context.Depth,
                subAgent.AgentId, context.MaxReferenceDepth), ct);
        return new AiSubAgentResult(reply.Content, tokens.Input, tokens.Output);
    }

    /// <summary>
    /// 子会话 threadId 规范化：会话键限长 64 且不含 ':'；超长按 SHA256 前 32 位十六进制折叠，保证稳定映射。
    /// </summary>
    private static string NormalizeThreadId(string threadId)
        => AiSessionKeys.IsValid(threadId)
            ? threadId
            : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(threadId)))[..32];

    /// <summary>
    /// 非流式对话核心：<paramref name="turnInfo"/> 为 null 表示顶层请求，否则为子智能体归因；返回回复与本轮 token 用量。
    /// </summary>
    private async Task<(AiChatReply Reply, TokenUsage Tokens)> ChatCoreAsync(AiChatRequest request,
        MafTurnInfo? turnInfo, CancellationToken ct = default)
    {
        turnInfo ??= MafTurnInfo.Root(idGenerator, MafTurnInfo.DefaultMaxReferenceDepth);
        var startedAt = Stopwatch.GetTimestamp();
        MafConversation? conversation = null;
        string? degradedFrom = null;
        var tokens = new TokenUsage(0, 0);
        var success = false;
        string? reasoningRaw = null;
        // "是否真的触达了模型"：配置错误/配额拒绝不写用量行（否则拒一次记一行，配额会被自己越锁越死）
        var attempted = false;
        var reserved = new List<ReservedQuota>();

        try
        {
            // 配置阶段失败（缺密钥/端点非法）不降级：那是在掩盖配置问题，必须让管理员看到
            conversation = await PrepareAsync(request, null, ct, turnInfo: turnInfo);
            if (!IsPreview(request))
            {
                await ReserveQuotaAsync(conversation, reserved, ct);
            }
            attempted = true;

            if (conversation.NoHitReply is not null)
            {
                var noHitAnswer = await contentMasker.MaskAsync(conversation.NoHitReply, ct);
                if (!IsPreview(request))
                {
                    await AppendTurnAsync(conversation, noHitAnswer, tokens, degradedFrom, startedAt,
                        IsSubAgentThread: turnInfo is not null, isAutomatedRun: request.AutoRun is not null);
                }
                success = true;
                return (new AiChatReply(conversation.SessionId, noHitAnswer, conversation.Model.ModelName,
                        conversation.Model.ModelKey, degradedFrom, conversation.Citations,
                        EffectiveParameters: conversation.EffectiveParameters),
                    tokens);
            }

            string rawAnswer;
            var degradedChain = new List<string>();
            AgentResponse? completed = null;
            while (true)
            {
                try
                {
                    completed = await conversation.Agent.RunAsync(conversation.Messages, conversation.Session,
                        cancellationToken: ct);
                    tokens = MessageUsage(completed.Messages);
                    rawAnswer = PickAnswer(completed);
                    reasoningRaw = PickReasoning(completed.Messages);
                    break;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    var fallback = await ResolveFallbackAsync(conversation.Model, ct);
                    if (fallback is null)
                    {
                        throw;
                    }

                    Log.LogModelCallFailed(_logger, ex, conversation.Model.ModelKey, fallback.ModelKey);

                    // 记录本跳失败模型；归还其预留（失败调用不计配额），再沿链降级重投
                    degradedChain.Add(conversation.Model.ModelKey);
                    if (!IsPreview(request))
                    {
                        await ReleaseReservedAsync(reserved);
                    }
                    conversation = await PrepareAsync(request, fallback, ct, conversation, turnInfo);
                    if (!IsPreview(request))
                    {
                        await ReserveQuotaAsync(conversation, reserved, ct);
                    }
                }
            }

            degradedFrom = BuildDegradedChain(degradedChain, conversation.Model.ModelKey);

            // 掩码或落库失败不触发模型降级，且不能把未完成服务计为配额消耗
            var answer = await contentMasker.MaskAsync(rawAnswer, ct);
            if (citationBinder is not null && conversation.Citations.Count > 0)
            {
                var bound = await BindCitationsAsync(conversation, answer, ct);
                if (bound is not null)
                {
                    answer = bound.Answer;
                    conversation = conversation with { Citations = bound.Citations };
                }
            }
            var reasoningContent = string.IsNullOrWhiteSpace(reasoningRaw)
                ? null
                : await contentMasker.MaskAsync(reasoningRaw, ct);
            if (!IsPreview(request))
            {
                await AppendTurnAsync(conversation, answer, tokens, degradedFrom, startedAt,
                    PersistableReasoning(reasoningContent), turnInfo is not null, request.AutoRun is not null);
            }
            var recommendations = await RecommendQuestionsAsync(conversation, answer, ct);
            success = true;
            // 自动运行轨迹：仅聚合调用名称与结果摘要（非流式无逐调用计时，耗时留空）
            var toolCallTraces = request.AutoRun is null || completed is null
                ? null
                : ExtractToolCallTraces(completed);
            return (new AiChatReply(conversation.SessionId, answer, conversation.Model.ModelName,
                    conversation.Model.ModelKey, degradedFrom, conversation.Citations, reasoningContent,
                    recommendations.Count > 0 ? recommendations : null, conversation.EffectiveParameters,
                    InputTokens: 0, OutputTokens: 0, ToolCalls: 0,
                    ToolCallTraces: toolCallTraces is { Count: > 0 } ? toolCallTraces : null),
                tokens);
        }
        finally
        {
            if (conversation is not null && attempted)
            {
                if (success)
                {
                    await RecordOutputAsync(conversation.Model.ModelKey, tokens.Output);
                }
                else
                {
                    await ReleaseReservedAsync(reserved);
                }

                if (!IsPreview(request))
                {
                    await RecordUsageAsync(conversation, success, stream: false, startedAt, tokens, degradedFrom,
                        turnInfo);
                }
            }
        }
    }

    public async IAsyncEnumerable<AiChatStreamChunk> ChatStreamAsync(AiChatRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var startedAt = Stopwatch.GetTimestamp();
        MafConversation? conversation = null;
        IAsyncEnumerator<AgentResponseUpdate>? enumerator = null;
        string? degradedFrom = null;
        var tokens = new TokenUsage(0, 0);
        var completed = false;
        var serviceAttempted = false;
        var usageRecorded = false;
        var quotaSettled = false;
        var reserved = new List<ReservedQuota>();
        var answer = new StringBuilder();
        var reasoning = new StringBuilder();
        // 工具阶段帧：callId → (显示名, 原始工具名, 开始时刻)，用于在结果帧给出耗时并识别文档提案
        var toolCalls = new Dictionary<string, (string Name, string ToolName, long Started, string? SubAgentName)>(StringComparer.Ordinal);
        var turnInfo = MafTurnInfo.Root(idGenerator, MafTurnInfo.DefaultMaxReferenceDepth);

        try
        {
            conversation = await PrepareAsync(request, null, ct, turnInfo: turnInfo);
            if (!IsPreview(request))
            {
                await ReserveQuotaAsync(conversation, reserved, ct);
            }
            // 流式回复按滑窗增量掩码（跨帧词不漏掩码）；掩码后的文本同时用于下发与落库
            var mask = await contentMasker.StartAsync(ct);
            var reasoningMask = await contentMasker.StartAsync(ct);

            // 上下文重置提示（模型变更/超过活跃窗口）：一次性 phase 帧，前端展示后继续正常流式
            if (conversation.ContextReset)
            {
                yield return CreateStreamChunk(conversation, string.Empty, false, degradedFrom,
                    "context_reset", "上下文已重置");
            }

            if (conversation.NoHitReply is not null)
            {
                serviceAttempted = true;
                var visible = mask.Push(conversation.NoHitReply) + mask.Flush();
                if (!IsPreview(request))
                {
                    await AppendTurnAsync(conversation, visible, tokens, degradedFrom, startedAt,
                        IsSubAgentThread: turnInfo is not null, isAutomatedRun: request.AutoRun is not null);
                    await RecordUsageAsync(conversation, true, stream: true, startedAt, tokens, degradedFrom,
                        turnInfo);
                }
                usageRecorded = true;
                completed = true;
                quotaSettled = visible.Length > 0;
                yield return CreateStreamChunk(conversation, visible, false, degradedFrom,
                    "no_hit", "未检索到相关知识");
                yield return CreateStreamChunk(conversation, string.Empty, true, degradedFrom);
                yield break;
            }

            // 首字节前的失败可以整体重投到降级模型；一旦下发过增量就不再换模型（避免"半句话换人"）。
            // 这一段必须在第一个 yield 之前，才能用 try/catch（迭代器不允许在含 catch 的 try 里 yield）。
            serviceAttempted = true;
            var streamChain = new List<string>();
            StreamOpenResult updates;
            while (true)
            {
                updates = await OpenStreamAsync(conversation, ct).ConfigureAwait(false);
                if (updates.Exception is null)
                {
                    break;
                }

                var fallback = await ResolveFallbackAsync(conversation.Model, ct);
                if (fallback is null)
                {
                    ExceptionDispatchInfo.Capture(updates.Exception).Throw();
                    yield break;
                }

                Log.LogStreamFirstFrameFailed(_logger, updates.Exception, conversation.Model.ModelKey,
                    fallback.ModelKey);

                // 记录本跳失败模型；归还预留后沿链降级重投，直到链耗尽
                streamChain.Add(conversation.Model.ModelKey);
                if (!IsPreview(request))
                {
                    await ReleaseReservedAsync(reserved);
                }
                quotaSettled = true;
                conversation = await PrepareAsync(request, fallback, ct, conversation, turnInfo);
                if (!IsPreview(request))
                {
                    await ReserveQuotaAsync(conversation, reserved, ct);
                }
                quotaSettled = false;
            }

            degradedFrom = BuildDegradedChain(streamChain, conversation.Model.ModelKey);

            enumerator = updates.Enumerator!;
            // 累积可见输出：用户中止时若已有增量，也要按"部分内容"落库
            if (updates.HasCurrent)
            {
                do
                {
                    var update = enumerator.Current;
                    tokens = tokens.Add(update.Contents);

                    // 工具调用阶段帧：复用 phase/phaseText，前端时间线直接渲染（不新增流式字段）
                    foreach (var content in update.Contents)
                    {
                        if (content is FunctionCallContent call)
                        {
                            // 子智能体调用：显示子智能体名称而非工具名 agent_{id}
                            var subAgentName = ResolveSubAgentName(conversation, call.Name);
                            var display = subAgentName ?? AiToolDisplayNames.Resolve(call.Name);
                            toolCalls[call.CallId] = (display, call.Name, Stopwatch.GetTimestamp(), subAgentName);
                            yield return CreateStreamChunk(conversation, string.Empty, false, degradedFrom,
                                "tool_call",
                                subAgentName is null ? $"正在调用「{display}」" : $"正在调用子智能体「{display}」");
                        }
                        else if (content is FunctionResultContent result)
                        {
                            var display = toolCalls.Remove(result.CallId, out var state) ? state.Name : "工具";
                            var elapsed = state.Started > 0
                                ? Stopwatch.GetElapsedTime(state.Started).TotalMilliseconds
                                : 0;
                            // 子智能体结果：出队本次调用的耗时/token（工具侧在完成时入队），随帧下发供时间线展示
                            AiSubAgentCallInfo? subAgentInfo = null;
                            if (state.SubAgentName is not null
                                && conversation.SubContext?.Invocations.TryDequeue(out var invocation) == true)
                            {
                                subAgentInfo = invocation with { DurationMs = Math.Max(invocation.DurationMs, elapsed) };
                            }

                            var phaseText = subAgentInfo is { } info
                                ? $"已调用子智能体「{info.Name}」（{Math.Max(0, (int)info.DurationMs)}ms · "
                                    + $"{info.InputTokens}/{info.OutputTokens} token）"
                                : $"{display}完成（{Math.Max(0, (int)elapsed)}ms）";
                            yield return CreateStreamChunk(conversation, string.Empty, false, degradedFrom,
                                "tool_result", phaseText, subAgent: subAgentInfo);

                            // 提案类工具（文档/工作流）：从轮级槽位取走本轮提案，随帧下发一次性 pendingAction
                            if (proposalState?.TakePending() is { } pending)
                            {
                                yield return CreateStreamChunk(conversation, string.Empty, false, degradedFrom,
                                    pendingAction: pending);
                            }
                        }
                    }

                    // 思考内容走独立帧（reasoningDelta），绝不混入正文 delta
                    var reasoningDelta = ExtractReasoning(update.Contents);
                    if (reasoningDelta.Length > 0)
                    {
                        var visibleReasoning = reasoningMask.Push(reasoningDelta);
                        if (visibleReasoning.Length > 0)
                        {
                            reasoning.Append(visibleReasoning);
                            yield return CreateStreamChunk(conversation, string.Empty, false, degradedFrom,
                                "reasoning", null, visibleReasoning);
                        }
                    }

                    if (!string.IsNullOrEmpty(update.Text))
                    {
                        // 增量过滑窗，可能返回空串（仍在词边界窗口内）
                        var text = mask.Push(update.Text);
                        if (text.Length > 0)
                        {
                            answer.Append(text);
                            yield return CreateStreamChunk(conversation, text, false, degradedFrom);
                        }
                    }
                } while (await enumerator.MoveNextAsync());
            }

            // 冲刷词边界窗口内的残余文本（无残余返回空串）
            var tail = mask.Flush();
            if (tail.Length > 0)
            {
                answer.Append(tail);
                yield return CreateStreamChunk(conversation, tail, false, degradedFrom);
            }

            // 冲刷思考通道的残余文本（无残余返回空串）
            var reasoningTail = reasoningMask.Flush();
            if (reasoningTail.Length > 0)
            {
                reasoning.Append(reasoningTail);
                yield return CreateStreamChunk(conversation, string.Empty, false, degradedFrom,
                    "reasoning", null, reasoningTail);
            }

            completed = true;
            // 引用绑定（PRD F5.1）：流式增量无法回收，若重写后文本变化则下发整体重写帧，
            // 前端用最终文本渲染引用锚点（P3）；随后 done 帧携带过滤后的最终引用集。
            if (citationBinder is not null && conversation.Citations.Count > 0 && answer.Length > 0)
            {
                var bound = await BindCitationsAsync(conversation, answer.ToString(), ct);
                if (bound is not null)
                {
                    if (!string.Equals(bound.Answer, answer.ToString(), StringComparison.Ordinal))
                    {
                        yield return CreateStreamChunk(conversation, bound.Answer, false, degradedFrom,
                            "answer_final");
                    }
                    answer.Clear();
                    answer.Append(bound.Answer);
                    conversation = conversation with { Citations = bound.Citations };
                }
            }
            // 推荐问题在主回答之后、done 之前下发；不写用量、不占配额，失败静默
            var recommendations = await RecommendQuestionsAsync(conversation, answer.ToString(), ct);
            if (recommendations.Count > 0)
            {
                yield return CreateStreamChunk(conversation, string.Empty, false, degradedFrom,
                    "recommendations", null, null, recommendations);
            }

            yield return CreateStreamChunk(conversation, string.Empty, true, degradedFrom);
        }
        finally
        {
            try
            {
                if (enumerator is not null)
                {
                    await enumerator.DisposeAsync();
                }
            }
            catch (Exception ex)
            {
                Log.LogStreamDisposeFailed(_logger, ex, conversation?.SessionId, conversation?.Model.ModelKey);
            }

            if (conversation is not null)
            {
                // 客户端 abort（ct 已取消）时同样保存：用 None，且仅在有可见输出时写入
                if (!IsPreview(request))
                {
                    await AppendTurnAsync(conversation, answer.ToString(), tokens, degradedFrom, startedAt,
                        PersistableReasoning(reasoning.ToString()), turnInfo is not null, request.AutoRun is not null);
                    if (serviceAttempted && !usageRecorded)
                    {
                        await RecordUsageAsync(conversation, completed, stream: true, startedAt, tokens,
                            degradedFrom, turnInfo);
                    }
                }
            }

            // 首个可见输出前的失败、取消或主动 Dispose 都不计为已服务
            if (!quotaSettled && answer.Length == 0 && !IsPreview(request))
            {
                await ReleaseReservedAsync(reserved);
            }
            else if (quotaSettled)
            {
                // 已服务的调用按上游实返追加输出 token；零产出时预扣随失败路径一并归还
                await RecordOutputAsync(conversation?.Model.ModelKey ?? string.Empty, tokens.Output);
            }
        }
    }

    /// <summary>由工具名解析子智能体展示名（agent_{id}）；非子智能体工具或本轮未挂载返回 null。</summary>
    private static string? ResolveSubAgentName(MafConversation conversation, string toolName)
    {
        const string prefix = "agent_";
        if (!toolName.StartsWith(prefix, StringComparison.Ordinal)
            || !conversation.SubAgentNames.TryGetValue(
                long.TryParse(toolName[prefix.Length..], out var agentId) ? agentId : 0, out var name))
        {
            return null;
        }

        return name;
    }

    private static AiChatStreamChunk CreateStreamChunk(MafConversation conversation, string delta, bool done,
        string? degradedFrom, string? phase = null, string? phaseText = null, string? reasoningDelta = null,
        IReadOnlyList<string>? recommendations = null, AiPendingAction? pendingAction = null,
        AiSubAgentCallInfo? subAgent = null)
        => new(conversation.SessionId, delta, done, conversation.Model.ModelKey, degradedFrom, phase, phaseText,
            conversation.Citations.Count > 0 ? conversation.Citations : null,
            conversation.PublishedAgent.AgentId, conversation.PublishedAgent.AgentVersionId,
            conversation.Scope.Kind, conversation.Scope.ScopeId, reasoningDelta, recommendations, pendingAction,
            conversation.EffectiveParameters, subAgent);

    /// <summary>
    /// 打开流式迭代并预取第一个增量：把首字节前失败抽成可判断结果，使降级能在首个 <c>yield</c> 之前完成。
    /// </summary>
    private static async Task<StreamOpenResult> OpenStreamAsync(MafConversation conversation, CancellationToken ct)
    {
        IAsyncEnumerator<AgentResponseUpdate>? enumerator = null;
        try
        {
            enumerator = conversation.Agent
                .RunStreamingAsync(conversation.Messages, conversation.Session, cancellationToken: ct)
                .GetAsyncEnumerator(ct);

            // 只有一个 update 的极端情况也要能下发：HasCurrent 标记而非"移动后就绪"
            if (!await enumerator.MoveNextAsync())
            {
                return new StreamOpenResult(enumerator, false, null);
            }

            return new StreamOpenResult(enumerator, true, null);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            // 上游超时通常表现为 TaskCanceledException（ct 未取消）：与连接/5xx 同类，
            // 应交给调用方做"首帧前单层降级"，而不是当成用户中止直接失败。
            if (enumerator is not null)
            {
                try { await enumerator.DisposeAsync(); } catch { }
            }
            return new StreamOpenResult(null, false, ex);
        }
        catch (OperationCanceledException)
        {
            if (enumerator is not null)
            {
                try { await enumerator.DisposeAsync(); } catch { }
            }
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (enumerator is not null)
            {
                await enumerator.DisposeAsync();
            }
            return new StreamOpenResult(null, false, ex);
        }
    }

    /// <summary>流打开结果：<see cref="HasCurrent"/>=false 表示没有任何增量（空回复）</summary>
    private sealed record StreamOpenResult(
        IAsyncEnumerator<AgentResponseUpdate>? Enumerator,
        bool HasCurrent,
        Exception? Exception);

    /// <summary>
    /// 一次对话的运行时上下文（模型 + Agent + 无状态会话 + 待发送消息 + 本轮原始输入）；
    /// <paramref name="Turn"/> 承载父子轮归因，父行 id 需预生成才能让子行引用。
    /// </summary>
    private sealed record MafConversation(
        string SessionId,
        AiModelDescriptor Model,
        AIAgent Agent,
        AgentSession Session,
        List<ChatMessage> Messages,
        string UserContent,
        string? AttachmentsJson,
        bool ContextReset,
        AiPublishedAgent PublishedAgent,
        AiChatScope Scope,
        IReadOnlyList<AiChatHistoryMessage> KnowledgeContext,
        IReadOnlyList<AiChatHistoryMessage> MemoryContext,
        IReadOnlyList<AiChatCitation> Citations,
        string? NoHitReply,
        /// <summary>本轮实际生效的采样参数快照（覆盖后终值，用于回显与回溯）</summary>
        AiAgentModelParameters EffectiveParameters,
        MafTurnInfo Turn,
        /// <summary>子智能体调用上下文（含本轮流式统计队列）；无可用子智能体时为 null</summary>
        AiSubAgentCallContext? SubContext,
        /// <summary>本轮可用的子智能体 agentId → 展示名（供 tool_call/tool_result 帧解析）</summary>
        IReadOnlyDictionary<long, string> SubAgentNames);

    /// <summary>本轮用量归因：顶层 Depth=0、ParentTurnId=null；子调用由父链路传入深度与父行 id。</summary>
    internal sealed record MafTurnInfo(long TurnId, long? ParentTurnId, int Depth, long? SubAgentId,
        int MaxReferenceDepth)
    {
        /// <summary>深度上限缺省：发布快照未声明时沿用内部调优值（不落配置）。</summary>
        public const int DefaultMaxReferenceDepth = 8;

        public static MafTurnInfo Root(IIdGenerator? idGenerator, int maxReferenceDepth)
            => new(idGenerator?.NextId() ?? 0, null, 0, null, maxReferenceDepth);
    }

    /// <summary>token 用量（上游未返回时为 0）</summary>
    private readonly record struct TokenUsage(int Input, int Output)
    {
        public TokenUsage Add(IEnumerable<AIContent> contents)
        {
            var input = Input;
            var output = Output;
            foreach (var content in contents.OfType<UsageContent>())
            {
                input += (int)(content.Details.InputTokenCount ?? 0);
                output += (int)(content.Details.OutputTokenCount ?? 0);
            }
            return new TokenUsage(input, output);
        }
    }

    /// <summary>
    /// 准备模型、Agent 与会话：模型解析失败直接抛业务异常，不静默回落；<paramref name="model"/> 非空时直接使用。
    /// </summary>
    private async Task<MafConversation> PrepareAsync(AiChatRequest request, AiModelDescriptor? model,
        CancellationToken ct, MafConversation? previous = null, MafTurnInfo? turnInfo = null)
    {
        turnInfo ??= MafTurnInfo.Root(idGenerator, MafTurnInfo.DefaultMaxReferenceDepth);
        var settings = options.CurrentValue;
        if (!settings.Enabled)
        {
            throw new AiChatException(AiChatErrorCodes.ModelUnavailable,
                "AI 能力未启用：请在「AI 模型配置」中启用一个模型");
        }
        if (request.Messages is not { Count: > 0 })
        {
            throw new DomainException("对话消息不能为空");
        }

        ValidateMessages(settings, request.Messages);

        // 服务端历史是唯一真相：每轮只能提交 1 条 user，客户端不得伪造 assistant/system
        if (request.Messages.Count != 1
            || !string.Equals(request.Messages[0].Role?.Trim(), "user", StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException("每轮只能提交 1 条 user 消息");
        }

        var only = request.Messages[0];
        var userContent = await contentMasker.MaskAsync(only.Content ?? string.Empty, ct);
        var attachments = only.Attachments ?? [];
        if (userContent.Length == 0 && attachments.Count == 0)
        {
            throw new DomainException("消息内容不能为空");
        }

        // 作用域互斥：智能体作用域与知识库作用域只能二选一，不静默取其一
        if (request.AgentId is > 0 && request.KnowledgeBaseId is > 0)
        {
            throw new AiChatException(AiChatErrorCodes.ScopeConflict, "不能同时指定智能体与知识库");
        }

        var publishedAgent = previous?.PublishedAgent ?? await ResolveAgentAsync(request, ct);
        // 顶层请求的深度上限取发布快照编排值（子智能体调用由父链路传入，不走此分支）——
        // 写死常量会让「引用深度」配置在运行期完全不生效。
        if (turnInfo.ParentTurnId is null)
        {
            turnInfo = turnInfo with
            {
                MaxReferenceDepth = publishedAgent.Config.Orchestration?.MaxReferenceDepth
                    ?? MafTurnInfo.DefaultMaxReferenceDepth
            };
        }

        var scope = previous?.Scope ?? await ResolveScopeAsync(request, publishedAgent, ct);
        if (model is null)
        {
            var resolved = await modelRegistry.ResolveAsync(
                string.IsNullOrWhiteSpace(request.ModelKey) ? publishedAgent.Config.ModelKey : request.ModelKey, ct);
            // 治理锁定：锁定模型的智能体拒绝用户指定的其他模型（PRD DES-04）。
            // 降级重投直接带 model（上一行分支不进），不受此约束——降级是管理员配置的治理行为。
            if (publishedAgent.Config.Governance is { AllowModelOverride: false }
                && !string.IsNullOrWhiteSpace(request.ModelKey)
                && !string.Equals(publishedAgent.Config.ModelKey, resolved.ModelKey, StringComparison.Ordinal))
            {
                throw new AiChatException(AiChatErrorCodes.ModelLocked,
                    "该智能体已锁定模型，如需更换请联系管理员");
            }

            model = resolved;
        }
        // 指令优先级：发布快照冻结提示词 → 模型级指令 → 全局 Ai:SystemPrompt。
        // 快照提示词是智能体资产的一部分，正常发布不会为空；后两级仅作兜底。
        model = ApplySnapshotParameters(model, publishedAgent.Config);
        // 本轮临时覆盖：只改采样参数，校验范围与发布口径同源；仅本轮生效、不落库。
        model = ApplySamplingOverride(model, publishedAgent.Config, request.Override);
        var effectiveParameters = new AiAgentModelParameters(model.Temperature, model.TopP,
            model.MaxOutputTokens, model.ReasoningEffort, model.ReasoningOutput);

        // 装配顺序：全局/模型级兜底 → 智能体冻结提示词（同一级取先非空者）→ 模式协议段（仅非 default）。
        // 模式协议走平台槽位：资产缺失/熔断时回退内置正文，治理面故障不中断对话。
        var instructions = FirstNonEmpty(publishedAgent.Config.Prompt.Content, model.SystemPrompt,
            settings.SystemPrompt);
        var chatMode = ResolveChatMode(publishedAgent);
        if (!string.Equals(chatMode, AiChatModes.Default, StringComparison.Ordinal))
        {
            var protocolSlot = string.Equals(chatMode, AiChatModes.Ask, StringComparison.Ordinal)
                ? AiPromptSlots.WorkAsk
                : AiPromptSlots.WorkPlan;
            var protocol = (promptSlotProvider is null
                ? null
                : await promptSlotProvider.ResolveAsync(protocolSlot, ct))
                ?? AiPromptSlots.BuiltIn(protocolSlot);
            if (!string.IsNullOrWhiteSpace(protocol))
            {
                instructions = string.IsNullOrWhiteSpace(instructions)
                    ? protocol.Trim()
                    : instructions.Trim() + "\n\n" + protocol.Trim();
            }
        }

        // 附件护栏：总开关 → 显式同意 → 视觉能力 → 归属/体积/抽取（由 loader 校验）
        var resolvedAttachments = Array.Empty<AiResolvedAttachment>();
        if (attachments.Count > 0)
        {
            if (!settings.Attachment.Enabled)
            {
                throw new AiChatException(AiChatErrorCodes.UpstreamError, "管理员已关闭附件功能");
            }

            var attachmentUserId = currentUser.UserId ?? 0;
            if (settings.Attachment.RequireConsent
                && !await preferenceStore.HasAttachmentConsentAsync(attachmentUserId, ct))
            {
                throw new AiChatException(AiChatErrorCodes.ConsentRequired,
                    "请先确认上传内容使用条款后再发送附件");
            }

            // 视觉能力门槛：图片直接送模型；PDF 不可读页可由同一模型“页面图像转录”兜底
            // （用户未上传图片时，模型无视觉能力不属于参数错误，属于能力降级，由上下文自行关闭）
            if (attachments.Any(attachment => attachment.IsImage) && !model.SupportsVision)
            {
                throw new ServiceException("该模型不支持图片输入，请切换支持视觉的模型或移除图片");
            }

            var vision = new AiAttachmentVisionContext(settings.Attachment.VisionFallbackEnabled, model);
            resolvedAttachments = (await attachmentLoader.LoadAsync(attachmentUserId, attachments, vision, ct))
                .ToArray();
        }

        // 前端传入的会话序号必须与删除端点同口径校验（限长、不含 ':'），否则可拼接出越权键
        if (!string.IsNullOrWhiteSpace(request.SessionId) && !AiSessionKeys.IsValid(request.SessionId))
        {
            throw new DomainException("会话标识不合法");
        }

        // 预览模式每轮新上下文：忽略客户端 sessionId，避免草稿调试污染真实会话历史
        var sessionId = IsPreview(request) || string.IsNullOrWhiteSpace(request.SessionId)
            ? Guid.NewGuid().ToString("N")
            : request.SessionId.Trim();

        // 工具集同时受模型能力、发布快照和当前用户授权三重约束；MCP 服务引用由关系表回填。
        var toolBudget = new AiToolTurnBudget(settings.Tools);
        var allTools = new List<AITool>();
        // 子智能体工具：只挂载发布快照声明且当前端可见者；
        // 嵌套调用上下文由本轮归因推导，深度 +1、父行 id 指向本轮用量行。
        var subAgents = Array.Empty<AiPublishedAgent>();
        AiSubAgentCallContext? subContext = null;
        if (model.SupportsTools)
        {
            if (subAgentInvoker is not null && publishedAgent.SubAgentIds is { Count: > 0 })
            {
                var domain = await clientDomain.GetDomainAsync(ct);
                subAgents = (await agentRuntimeReader.ListPublishedByIdsAsync(publishedAgent.SubAgentIds, domain, ct))
                    .Where(sub => publishedAgent.SubAgentIds.Contains(sub.AgentId)).ToArray();
                subContext = new AiSubAgentCallContext(turnInfo.TurnId, turnInfo.Depth + 1,
                    sessionId, turnInfo.MaxReferenceDepth, Preview: IsPreview(request),
                    AutoRun: request.AutoRun);
            }

            var visibleTools = await toolCatalog.GetVisibleFunctionsAsync(currentUser.IsAdmin, RoleIds(currentUser),
                publishedAgent.RuntimeSkills,
                excludeWriteTools: string.Equals(chatMode, AiChatModes.Ask, StringComparison.Ordinal),
                subAgents: subAgents, subContext: subContext, subAgentInvoker: subAgentInvoker,
                skillRefs: publishedAgent.SkillRefs,
                autoExecutableWriteTools: request.AutoRun?.AutoExecutableWriteTools, ct: ct);
            // 统一护栏：超时 / 错误信封 / 结果硬上限 / 指标（M0）
            var timeout = TimeSpan.FromSeconds(Math.Max(1, settings.Tools.TimeoutSeconds));
            var hardCap = Math.Min(Math.Max(1, settings.Tools.HardResultCharsCap),
                Math.Max(1, settings.Tools.MaxTotalResultChars));
            allTools.AddRange(visibleTools.Select(function =>
                (AITool)new GuardedAIFunction(function, timeout, hardCap, toolBudget,
                    autoRun: request.AutoRun is null ? null : autoRunBudget)));
        }

        var agent = CreateAgent(model, allTools, instructions);

        // 单轮文档预算与提案归属在此绑定：降级重投会重新进入 PrepareAsync，从而重置计数（F4）。
        documentToolService?.BeginTurn(new AiDocumentTurnBudget(settings.DocumentTools), sessionId,
            currentUser.UserId ?? 0);
        // 工作流发起提案绑定本轮归属（提案落库必须归属到会话与用户）
        workflowToolService?.BeginTurn(sessionId, currentUser.UserId ?? 0);
        // 调度提案同点绑定本轮归属（降级重投会重新进入本方法，从而重新绑定）
        schedulingToolService?.BeginTurn(sessionId, currentUser.UserId ?? 0);
        // 轮级提案槽位同点清零：文档与工作流写工具共用，单轮最多一个提案
        proposalState?.BeginTurn();

        IReadOnlyList<AiChatHistoryMessage> knowledgeContext;
        IReadOnlyList<AiChatHistoryMessage> memoryContext;
        IReadOnlyList<AiChatCitation> citations;
        string? noHitReply;
        if (previous is null)
        {
            // 改写所需的最近历史必须只读且不产生副作用（不写回、不重置上下文代际），
            // 因此走 GetTurnsAsync 而非 FindContextAsync；开关关闭时连这次查询都不发。
            var recentHistory = await LoadRecentTurnsForCondenseAsync(scope, userContent, sessionId, ct);
            // 记忆召回与知识检索并行且各自独立超时：记忆慢不能拖住首帧
            var knowledgeTask = RetrieveKnowledgeAsync(scope, publishedAgent, userContent, recentHistory, model, ct);
            // 预览不召回长期记忆：调试场景不应把用户历史记忆带入，也无“记忆落库”语义
            var memoryTask = IsPreview(request)
                ? Task.FromResult<IReadOnlyList<AiChatHistoryMessage>>([])
                : RecallMemoryAsync(publishedAgent, userContent, ct);
            await Task.WhenAll(knowledgeTask, memoryTask);
            (knowledgeContext, citations, noHitReply) = await knowledgeTask;
            memoryContext = await memoryTask;
        }
        else
        {
            knowledgeContext = previous.KnowledgeContext;
            memoryContext = previous.MemoryContext;
            citations = previous.Citations;
            noHitReply = previous.NoHitReply;
        }

        // 历史与 RAG 参考资料共用发布快照中的字符预算；检索优先，剩余额度才用于历史。
        var userId = currentUser.UserId ?? 0;
        // 上下文消息上限：智能体编排预算为主，模型级 max_context_messages 非 0 时只能更小。
        var maxMessages = ResolveMaxMessages(publishedAgent);
        if (model.MaxContextMessages > 0)
        {
            maxMessages = Math.Min(maxMessages, model.MaxContextMessages);
        }

        var maxTurns = Math.Max(1, maxMessages / 2);
        var maxContextChars = Math.Clamp(ResolveMaxContextChars(publishedAgent), 1_000, 1_000_000);
        // 可用预算= 编排字符预算 − 本轮检索字符 − 系统指令字符；
        // token 口径同源换算后传给存储，使「触发判定」与「裁剪执行」用同一把尺（V4）。
        var retrievalChars = knowledgeContext.Sum(message => message.Content.Length);
        var instructionsChars = instructions?.Length ?? 0;
        var historyChars = Math.Max(1, maxContextChars - retrievalChars - instructionsChars);
        var compactionSettings = settings.Rag.Compaction;
        var capacityTokens = tokenCounter?.CharsToTokens(historyChars) ?? historyChars;
        var context = await sessionStore.FindContextAsync(userId, sessionId, model.ModelKey,
            publishedAgent.AgentId, publishedAgent.AgentVersionId, timeProvider.GetUtcNow().UtcDateTime,
            TimeSpan.FromMinutes(Math.Max(1, settings.SessionTtlMinutes)),
            maxTurns, historyChars, scope.Kind, scope.ScopeId, capacityTokens,
            new AiCompactionPolicy(compactionSettings.MinKeptTurns, compactionSettings.TriggerRatio,
                compactionSettings.TargetRatio), ct);
        if (!IsPreview(request) && context is { ContextReset: true })
        {
            await mediator.Send(new ResetAiChatContextCommand(sessionId, model.ModelKey,
                publishedAgent.AgentId, publishedAgent.AgentVersionId, scope.Kind, scope.ScopeId,
                timeProvider.GetUtcNow().UtcDateTime), ct);
        }

        // 摘要压缩：有被裁剪的历史时并入摘要前缀。
        // 库内摘要命中直接复用；否则调 LLM（成功则落库缓存），失败回退规则拼接（不落库，每次重算）。
        // 审计按来源分别记录一次：Trigger 按 ThroughSeq 幂等；Passive 每会话只记一条（存储层保证）。
        var history = context?.Messages ?? Array.Empty<AiChatHistoryMessage>();
        string? summary = null;
        if (context is { ContextReset: false, DroppedThroughSeq: > 0 }
            && context.Dropped is { Count: > 0 } droppedTurns)
        {
            summary = context.CachedSummary;
            if (summary is null)
            {
                var summaryMaxChars = Math.Clamp(
                    (int)(historyChars * compactionSettings.SummaryMaxRatio),
                    1, AiCompactionOptions.AiContextSummarizerMaxSummaryChars);
                var llmSummary = await summarizer.SummarizeAsync(model, droppedTurns, summaryMaxChars, ct);
                if (llmSummary is not null)
                {
                    summary = llmSummary;
                    try
                    {
                        await sessionStore.SaveContextSummaryAsync(userId, sessionId, llmSummary,
                            context.DroppedThroughSeq.Value, ct);
                    }
                    catch (Exception ex)
                    {
                        Log.LogSummarySaveFailed(_logger, ex, sessionId);
                    }
                }
                else
                {
                    summary = BuildRuleSummary(droppedTurns);
                }
            }

            if (!string.IsNullOrWhiteSpace(summary))
            {
                var source = context.CompactionSource ?? AiCompactionSources.Passive;
                try
                {
                    await sessionStore.AddCompactionAsync(new AiChatCompactionWrite(
                        userId, sessionId, model.ModelKey, publishedAgent.AgentId,
                        publishedAgent.AgentVersionId, context.DroppedThroughSeq.Value, summary,
                        Math.Max(1, droppedTurns.Count / 2), source), ct);
                }
                catch (Exception ex)
                {
                    Log.LogCompactionRecordFailed(_logger, ex, sessionId, source);
                }
            }
        }

        // Agent 每轮无状态：会话对象只承载本轮工具调用状态，上下文完全由服务端历史 + 本轮输入拼装
        var session = await agent.CreateSessionAsync(ct);
        return new MafConversation(sessionId, model, agent, session,
            BuildTurnMessages(history, knowledgeContext, memoryContext, userContent, resolvedAttachments, summary),
            userContent, AiAttachmentJson.Serialize(attachments), context is { ContextReset: true },
            publishedAgent, scope, knowledgeContext, memoryContext, citations, noHitReply, effectiveParameters,
            turnInfo, subContext, subAgents.ToDictionary(item => item.AgentId, item => item.Name));
    }

    /// <summary>
    /// 记忆召回（旁路增强）：部署/智能体开关任一关闭即跳过，失败或超时按无记忆继续；
    /// 内容过敏感词掩码后以单条 system 消息注入，不作为历史轮次落库。
    /// </summary>
    private async Task<IReadOnlyList<AiChatHistoryMessage>> RecallMemoryAsync(AiPublishedAgent agent,
        string userContent, CancellationToken ct)
    {
        if (memoryRetriever is null || !options.CurrentValue.Memory.Enabled)
        {
            return [];
        }
        // 智能体级开关：basic.memory 缺失视为开启（部署级开关仍是总闸）
        if (agent.Config.Basic?.Memory is { Enabled: false })
        {
            return [];
        }
        var userId = currentUser.UserId ?? 0;
        if (userId <= 0)
        {
            return [];
        }

        try
        {
            var settings = options.CurrentValue.Memory;
            var recalls = await memoryRetriever.RecallAsync(new AiMemoryRecallRequest(
                userId,
                agent.AgentId > 0 ? agent.AgentId : null,
                userContent,
                Math.Max(1, settings.MaxRecall),
                settings.MinScore), ct);
            if (recalls.Count == 0)
            {
                return [];
            }

            var lines = new List<string>(recalls.Count);
            foreach (var recall in recalls)
            {
                lines.Add($"- [{recall.MemoryType}] {await contentMasker.MaskAsync(recall.Content, ct)}");
            }

            // 包装措辞走平台槽位（缺失/熔断回退内置正文）；只影响表述，不改变召回与排序。
            var wrapper = (promptSlotProvider is null
                ? null
                : await promptSlotProvider.ResolveAsync(AiPromptSlots.MemoryRecall, ct))
                ?? AiPromptSlots.BuiltIn(AiPromptSlots.MemoryRecall);
            if (string.IsNullOrWhiteSpace(wrapper))
            {
                // 槽位注册表缺失时的最终兜底（正常部署必能取到内置正文）
                wrapper = "以下是关于该用户的历史记忆，仅供理解背景使用：";
            }

            return [new AiChatHistoryMessage("system", $"{wrapper.Trim()}\n{string.Join('\n', lines)}")];
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogMemoryRecallFailed(_logger, ex, agent.AgentId);
            return [];
        }
    }

    /// <summary>
    /// 解析本轮检索作用域：知识库作用域由知识模块裁决；未注册解析器时按「知识库不可用」显式拒绝，不静默退回。
    /// </summary>
    private async Task<AiChatScope> ResolveScopeAsync(AiChatRequest request, AiPublishedAgent agent,
        CancellationToken ct)
    {
        if (request.KnowledgeBaseId is not > 0)
        {
            return new AiChatScope(AiChatScopeKinds.Agent, agent.AgentId, agent.KnowledgeIds,
                agent.Config.Knowledge);
        }

        if (knowledgeScopeResolver is null)
        {
            throw new AiChatException(AiChatErrorCodes.ScopeUnavailable, "知识库不可用");
        }

        return await knowledgeScopeResolver.ResolveAsync(request.KnowledgeBaseId.Value, ct);
    }

    /// <summary>草稿预览模式：请求携带预览版本标识即生效（子调用传 0 继承语义）。</summary>
    private static bool IsPreview(AiChatRequest request) => request.PreviewAgentVersionId is not null;

    /// <summary>解析本轮智能体：草稿预览取草稿快照，其余走已发布口径。</summary>
    private async Task<AiPublishedAgent> ResolveAgentAsync(AiChatRequest request, CancellationToken ct)
    {
        if (request.PreviewAgentVersionId is > 0)
        {
            // 草稿可能尚未发布，不能走已发布口径；适用端恒管理端，停用资产也允许配置页调试
            var draft = await agentRuntimeReader.GetDraftAsync(request.PreviewAgentVersionId.Value, ct)
                ?? throw new AiChatException(AiChatErrorCodes.AgentUnavailable,
                    "智能体草稿不存在或已被覆盖，请保存后重试");
            return draft;
        }

        return await ResolvePublishedAgentAsync(request.AgentId, ct);
    }

    private async Task<AiPublishedAgent> ResolvePublishedAgentAsync(long? agentId, CancellationToken ct)
    {
        // 受众过滤必须发生在执行侧：列表过滤只影响可见性，直传 agentId 不能绕过适用端限制。
        // "不可见"与"不存在"同语义，避免探测未对外开放的智能体是否存在。
        var domain = await clientDomain.GetDomainAsync(ct);
        var agent = agentId is > 0
            ? await agentRuntimeReader.GetAsync(agentId.Value, domain, ct)
            : await agentRuntimeReader.GetByKeyAsync(AiBuiltInAgent.SystemAssistantKey, domain, ct);
        if (agent is not null)
        {
            return agent;
        }

        // 深链指定智能体不可用：显式拒绝（模型错误码不再复用，前端文案指向智能体治理对象）
        if (agentId is > 0)
        {
            throw new AiChatException(AiChatErrorCodes.AgentUnavailable, "智能体不可用或尚未发布，请联系管理员检查发布状态与受众配置");
        }

        // 系统助手缺失（种子缺失/被删/未发布）：兜底编排——智能体是可选增强，不能阻塞对话
        //（与 /ai/config 的 enabled 口径一致，docs/需求说明-05-AI.md FR-5.9）。
        // 默认模型与全局提示词由 PrepareAsync 的既有回落链承担（ModelKey/Prompt.Content 置空）。
        return BuildFallbackAgent();
    }

    /// <summary>兜底编排快照（AgentId=0，无发布版本）：默认模型 + 全局提示词 + 零知识/工具预算。</summary>
    private static AiPublishedAgent BuildFallbackAgent()
    {
        var snapshot = new AiAgentSnapshot(
            "single",
            string.Empty, // ResolveAsync(空) 回落注册表默认模型
            new AiAgentPromptSnapshot(AiBuiltInAgent.SystemAssistantPromptKey, 0, string.Empty), // 回落模型级/全局 Ai:SystemPrompt
            new AiAgentModelParameters(),
            new AiAgentKnowledgeConfig(RecallEnabled: false),
            new AiAgentSkillsConfig(),
            new AiAgentOrchestrationConfig(),
            new AiAgentBasicConfig());
        return new AiPublishedAgent(0, 0, "system-fallback", "系统助手", null, 0,
            string.Empty, snapshot, []);
    }

    /// <summary>发布快照冻结的采样参数覆盖模型资产默认值；提示词由调用方单独解析。</summary>
    private static AiModelDescriptor ApplySnapshotParameters(AiModelDescriptor model, AiAgentSnapshot snapshot)
        => model with
        {
            Temperature = snapshot.Parameters.Temperature ?? model.Temperature,
            TopP = snapshot.Parameters.TopP ?? model.TopP,
            MaxOutputTokens = snapshot.Parameters.MaxOutputTokens ?? model.MaxOutputTokens,
            ReasoningEffort = snapshot.Parameters.ReasoningEffort ?? model.ReasoningEffort,
            ReasoningOutput = snapshot.Parameters.ReasoningOutput ?? model.ReasoningOutput
        };

    /// <summary>
    /// 本轮临时采样覆盖：与快照默认值合并后统一校验取值范围，null 字段保持快照值；
    /// 仅本轮生效、不落库、不受 <c>AllowModelOverride</c> 约束。
    /// </summary>
    private static AiModelDescriptor ApplySamplingOverride(AiModelDescriptor model, AiAgentSnapshot snapshot,
        AiSamplingOverride? overview)
    {
        if (overview is null)
        {
            return model;
        }

        // 先合成再校验：保证「覆盖 + 快照」整体仍合法（快照值非法时本轮覆盖一并拒绝）
        AiAgentConfigCodec.NormalizeParameters(new AiAgentModelParameters(
            overview.Temperature ?? snapshot.Parameters.Temperature,
            overview.TopP ?? snapshot.Parameters.TopP,
            overview.MaxOutputTokens ?? snapshot.Parameters.MaxOutputTokens,
            overview.ReasoningEffort ?? snapshot.Parameters.ReasoningEffort));

        return model with
        {
            Temperature = overview.Temperature ?? model.Temperature,
            TopP = overview.TopP ?? model.TopP,
            MaxOutputTokens = overview.MaxOutputTokens ?? model.MaxOutputTokens,
            ReasoningEffort = overview.ReasoningEffort ?? model.ReasoningEffort
        };
    }

    /// <summary>会话工作模式：缺失/未知按 default 处理（与配置归一口径一致）。</summary>
    private static string ResolveChatMode(AiPublishedAgent agent)
        => AiChatModes.Normalize(agent.Config.Basic?.ChatMode);

    /// <summary>
    /// 只读最近 N 轮供多轮查询改写：仅在确实检索 + 改写开关开启 + 改写器已注册时发查询；
    /// 读失败只告警并退化为无历史，不阻断对话。
    /// </summary>
    private async Task<IReadOnlyList<ConversationTurn>> LoadRecentTurnsForCondenseAsync(AiChatScope scope,
        string question, string sessionId, CancellationToken ct)
    {
        if (queryCondenser is null || ragOptions is null || !ragOptions.CurrentValue.QueryCondenseEnabled)
        {
            return [];
        }

        var recall = scope.Config;
        if (scope.KnowledgeIds.Count == 0 || !recall.RecallEnabled || string.IsNullOrWhiteSpace(question))
        {
            return [];
        }

        var maxTurns = Math.Clamp(ragOptions.CurrentValue.QueryCondenseMaxHistoryTurns, 1, 10);
        try
        {
            // GetTurnsAsync 只读、只取当前上下文代际、不写回；limit 为消息条数（一轮 = user + assistant）。
            var result = await sessionStore.GetTurnsAsync(currentUser.UserId ?? 0, sessionId, null, maxTurns * 2, ct);
            if (result.Turns.Count == 0)
            {
                return [];
            }

            return result.Turns
                .Select(turn => new ConversationTurn(turn.Role, turn.Content))
                .ToArray();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogRecentTurnsLoadFailed(_logger, ex, sessionId);
            return [];
        }
    }

    /// <summary>
    /// Multi-Query：按 <c>Ai:Rag:QueryExpandEnabled</c> 生成语义等价变体做多向量召回；
    /// 开关关闭/扩展器未注册/返回空/调用失败一律退化为 <c>null</c>，变体不进 prompt。
    /// </summary>
    private async Task<IReadOnlyList<string>?> ExpandQueriesAsync(AiModelDescriptor model, string question,
        CancellationToken ct)
    {
        if (queryExpander is null || ragOptions is null || !ragOptions.CurrentValue.QueryExpandEnabled)
        {
            return null;
        }

        try
        {
            var expanded = await queryExpander.ExpandAsync(new QueryExpandRequest(
                model, question, Math.Clamp(ragOptions.CurrentValue.QueryExpandMaxVariants, 1, 10)), ct);
            if (expanded.Expanded && expanded.Queries.Count > 0)
            {
                AiKnowledgeMetrics.QueryExpandedCount.Add(1);
                return expanded.Queries;
            }

            AiKnowledgeMetrics.QueryExpandFallbackCount.Add(1);
            return null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            AiKnowledgeMetrics.QueryExpandFallbackCount.Add(1);
            Log.LogQueryExpandFailed(_logger, ex, model.ModelKey);
            return null;
        }
    }

    private async Task<(IReadOnlyList<AiChatHistoryMessage> Context,
        IReadOnlyList<AiChatCitation> Citations, string? NoHitReply)> RetrieveKnowledgeAsync(
        AiChatScope scope, AiPublishedAgent agent, string? question, IReadOnlyList<ConversationTurn> recentHistory,
        AiModelDescriptor model, CancellationToken ct)
    {
        var recall = scope.Config;
        // 库已停用/删除：本轮按无命中处理，不中断会话（库重新启用后下一轮自动恢复）
        if (scope.IsDegraded)
        {
            return ([], [], DegradedNoHitReply);
        }

        if (scope.KnowledgeIds.Count == 0
            || !recall.RecallEnabled
            || string.IsNullOrWhiteSpace(question))
        {
            return ([], [], null);
        }

        if (knowledgeRetriever is null)
        {
            Log.LogKnowledgeRetrievalUnavailable(_logger, agent.AgentId, agent.AgentVersionId);
            return BuildNoHitResult(recall, scope);
        }

        // 改写只替换检索问题，不进入 prompt（BuildTurnMessages 仍用用户原文）。
        var retrievalQuestion = question;
        if (queryCondenser is not null && recentHistory.Count > 0)
        {
            try
            {
                var condensed = await queryCondenser.CondenseAsync(new QueryCondenseRequest(
                    model, question, recentHistory, ragOptions?.CurrentValue.QueryCondenseMaxOutputChars ?? 200), ct);
                if (condensed.Condensed && !string.IsNullOrWhiteSpace(condensed.Query))
                {
                    retrievalQuestion = condensed.Query;
                    AiKnowledgeMetrics.QueryCondensedCount.Add(1);
                }
                else
                {
                    AiKnowledgeMetrics.QueryCondenseFallbackCount.Add(1);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                // 实现契约要求"绝不抛出"，这里再兜一层：任何异常都退化为原问题。
                AiKnowledgeMetrics.QueryCondenseFallbackCount.Add(1);
                Log.LogQueryCondenseFailed(_logger, ex, agent.AgentId);
            }
        }

        // Multi-Query 扩展在对话侧生成（这里才有聊天模型），变体经请求传给检索侧做多向量召回。
        var alternativeQueries = await ExpandQueriesAsync(model, retrievalQuestion, ct);

        AiKnowledgeRetrievalResult retrieved;
        try
        {
            retrieved = await knowledgeRetriever.RetrieveAsync(new AiKnowledgeRetrievalRequest(
                currentUser.UserId ?? 0,
                agent.AgentId,
                agent.AgentVersionId,
                retrievalQuestion,
                scope.KnowledgeIds,
                recall,
                agent.Config.Orchestration.MaxContextChars,
                alternativeQueries), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 运行期知识不可用（停用、模型下线、向量服务抖动）按无命中降级，避免击穿整条对话；
            // 发布体检负责把这类问题提前暴露，运行期只做可观测的降级。
            Log.LogKnowledgeRetrievalFailed(_logger, ex, agent.AgentId, agent.AgentVersionId,
                string.Join(",", scope.KnowledgeIds));
            return BuildNoHitResult(recall, scope);
        }

        // 作用域白名单断言：知识库作用域只允许本库；智能体作用域只允许发布快照绑定的库集合。
        // 必须在构建上下文之前完成，并按引用白名单重建上下文——只删引用会让越界原文继续进 prompt。
        var allowedKnowledgeIds = string.Equals(scope.Kind, AiChatScopeKinds.Knowledge, StringComparison.Ordinal)
            ? new HashSet<long> { scope.ScopeId }
            : new HashSet<long>(scope.KnowledgeIds);
        var violations = 0;
        var citations = new List<AiChatCitation>(retrieved.Citations.Count);
        var bodies = new List<string?>(retrieved.Citations.Count);
        for (var index = 0; index < retrieved.Citations.Count; index++)
        {
            var citation = retrieved.Citations[index];
            if (!allowedKnowledgeIds.Contains(citation.KnowledgeId))
            {
                violations++;
                continue;
            }
            citations.Add(citation with
            {
                KnowledgeName = await contentMasker.MaskAsync(citation.KnowledgeName, ct),
                FileName = await contentMasker.MaskAsync(citation.FileName, ct),
                Snippet = await contentMasker.MaskAsync(citation.Snippet, ct)
            });
            bodies.Add(retrieved.ContextBlocks is { } blocks && index < blocks.Count
                ? blocks[index].Body
                : null);
        }

        if (violations > 0)
        {
            AiKnowledgeMetrics.ScopeViolationCount.Add(violations);
            Log.LogScopeViolation(_logger, scope.Kind, allowedKnowledgeIds.Count, violations);
        }

        if (citations.Count == 0)
        {
            return BuildNoHitResult(recall, scope);
        }

        // 按保留下来的引用重排上下文块并重新编号 [ID:N]（PRD F5.1：模型按此输出引用标记）；
        // 缺少正文块时无法保证原文不残留，直接按无命中处理。
        if (bodies.Any(body => body is null))
        {
            Log.LogScopeViolationRebuildUnavailable(_logger, scope.Kind, allowedKnowledgeIds.Count);
            return BuildNoHitResult(recall, scope);
        }
        var contextText = new StringBuilder("<knowledge_context>");
        for (var index = 0; index < citations.Count; index++)
        {
            var citation = citations[index];
            contextText.Append(CultureInfo.InvariantCulture, $"[ID:{index + 1}] 知识库：{citation.KnowledgeName}；文件：{citation.FileName}\n")
                .Append(bodies[index]).Append('\n');
        }
        contextText.Append("</knowledge_context>\n").Append(CitationPromptSpec);
        var context = new List<AiChatHistoryMessage>
        {
            new("system", await contentMasker.MaskAsync(contextText.ToString(), ct))
        };
        return (context, citations, null);
    }

    /// <summary>调用引用绑定；失败只告警并保留原答案与原引用，不中断会话。</summary>
    private async Task<AiCitationBindResult?> BindCitationsAsync(MafConversation conversation, string answer,
        CancellationToken ct)
    {
        try
        {
            return await citationBinder!.BindAsync(
                new AiCitationBindRequest(answer, currentUser.UserId ?? 0, conversation.Citations), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogCitationBindFailed(_logger, ex, conversation.SessionId);
            return null;
        }
    }

    private static (IReadOnlyList<AiChatHistoryMessage> Context, IReadOnlyList<AiChatCitation> Citations,
        string? NoHitReply) BuildNoHitResult(AiAgentKnowledgeConfig recall, AiChatScope scope)
    {
        if (recall.StrictNoHit)
        {
            var fallback = string.Equals(scope.Kind, AiChatScopeKinds.Knowledge, StringComparison.Ordinal)
                ? KnowledgeNoHitReply
                : DefaultNoHitReply;
            return ([], [], string.IsNullOrWhiteSpace(recall.NoHitReply) ? fallback : recall.NoHitReply);
        }

        return ([new AiChatHistoryMessage("system", NoHitGuidance)], [], null);
    }

    /// <summary>本轮已预留的额度条目：实际服务模型 + 预扣的输入 token（归还按同口径回退）。</summary>
    private readonly record struct ReservedQuota(string ModelKey, int InputTokens);

    /// <summary>
    /// 解析生效额度并预扣：次数与输入 token 双维度原子判定（Redis 不可用时按当日成功行降级）；
    /// 超限确定性拒绝、不走降级，否则会静默换成另一个模型。
    /// </summary>
    private async Task ReserveQuotaAsync(MafConversation conversation, List<ReservedQuota> reserved,
        CancellationToken ct)
    {
        var userId = currentUser.UserId ?? 0;
        // 角色与部门取会话快照：每轮解析零目录查询，角色授权后下一次请求即按新角色生效
        var subject = new AiQuotaSubject(userId, currentUser.DeptId, RoleIds(currentUser));
        var limit = await quotaResolver.ResolveAsync(subject, conversation.Model.ModelKey, false, ct);
        var inputTokens = CountInputTokens(conversation);
        var result = await quotaReserver.TryReserveAsync(userId, conversation.Model.ModelKey, limit, inputTokens, ct);
        if (!result.Allowed)
        {
            throw new AiChatException(AiChatErrorCodes.QuotaExceeded,
                BuildQuotaRejectedMessage(conversation.Model.DisplayName, limit, result.RejectedDimension));
        }

        reserved.Add(new ReservedQuota(conversation.Model.ModelKey, inputTokens));
    }

    /// <summary>
    /// 输入 token 预估：与历史裁剪共用 tokenizer；tokenizer 缺失时按启发式保守估算。
    /// </summary>
    private int CountInputTokens(MafConversation conversation)
    {
        var text = string.Join('\n', conversation.Messages.Select(message => message.Text ?? string.Empty));
        if (text.Length == 0)
        {
            return 0;
        }

        return tokenCounter?.Count(text) ?? Infrastructure.Abstractions.Text.TokenCounter.Heuristic(text);
    }

    /// <summary>按拒绝维度生成可操作文案（前端只按错误码分流，文案仅服务端日志/调试使用）。</summary>
    private static string BuildQuotaRejectedMessage(string displayName, AiQuotaLimit limit, string? dimension)
        => dimension is "token"
            ? $"模型「{displayName}」今日 token 已达上限（{limit.TokenLimit}），请明天再试或切换其他模型"
            : $"模型「{displayName}」今日调用次数已达上限（{limit.CallLimit} 次），请明天再试或切换其他模型";

    /// <summary>按上游实返追加输出 token 计数（尽力而为，统计失败不影响回复）。</summary>
    private async Task RecordOutputAsync(string modelKey, int outputTokens)
    {
        if (outputTokens <= 0 || string.IsNullOrEmpty(modelKey))
        {
            return;
        }

        var userId = currentUser.UserId ?? 0;
        try
        {
            await quotaReserver.RecordOutputAsync(userId, modelKey, outputTokens, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log.LogQuotaRecordOutputFailed(_logger, ex, userId, modelKey);
        }
    }

    /// <summary>归还预扣（失败调用不计配额；归还失败只告警，不影响主流程）</summary>
    private async Task ReleaseReservedAsync(List<ReservedQuota> reserved)
    {
        var userId = currentUser.UserId ?? 0;
        foreach (var item in reserved)
        {
            try
            {
                await quotaReserver.ReleaseAsync(userId, item.ModelKey, item.InputTokens, CancellationToken.None);
            }
            catch (Exception ex)
            {
                Log.LogQuotaReleaseFailed(_logger, ex, userId, item.ModelKey);
            }
        }

        reserved.Clear();
    }

    /// <summary>当前用户角色 ID（工具授权按角色命中；未登录返回空集合）</summary>
    private static long[] RoleIds(ICurrentUser currentUser)
        => currentUser.LoginUser?.Roles.Select(role => role.RoleId).Distinct().ToArray() ?? [];

    /// <summary>取第一个非空白值（提示词兜底：快照 → 模型级 → 全局）</summary>
    private static string? FirstNonEmpty(params string?[] values)
        => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();

    /// <summary>入参白名单与上限：角色只允许 user/assistant（拒绝 system 注入），
    /// 单条限 <see cref="MaxMessageChars"/>，条数不超过 <see cref="AiOptions.MaxMessages"/>。</summary>
    private static void ValidateMessages(AiOptions settings, IReadOnlyList<AiChatMessage> messages)
    {
        var maxCount = Math.Max(1, settings.MaxMessages);
        if (messages.Count > maxCount)
        {
            throw new DomainException($"消息条数不能超过 {maxCount} 条");
        }

        foreach (var message in messages)
        {
            var role = message.Role?.Trim().ToLowerInvariant();
            if (role is not ("user" or "assistant"))
            {
                throw new DomainException("不支持的消息角色");
            }

            if ((message.Content?.Length ?? 0) > MaxMessageChars)
            {
                throw new DomainException($"单条消息不能超过 {MaxMessageChars} 字符");
            }
        }
    }

    /// <summary>降级目标：按有序链取第一个存在且启用、同为 Chat 的模型；全部不可用返回 null，不静默重试。</summary>
    private async Task<AiModelDescriptor?> ResolveFallbackAsync(AiModelDescriptor model, CancellationToken ct)
    {
        foreach (var key in model.FallbackChain ?? [])
        {
            var fallback = await modelRegistry.FindAsync(key, ct);
            if (fallback is null || !string.Equals(fallback.ModelType, AiModelTypes.Chat, StringComparison.OrdinalIgnoreCase))
            {
                Log.LogFallbackUnavailable(_logger, model.ModelKey, key);
                continue;
            }

            return fallback;
        }

        return null;
    }

    /// <summary>拼接实际降级链路（如 m1→m2→m3）；未降级返回 null。</summary>
    private static string? BuildDegradedChain(List<string> failedModels, string servedModelKey)
        => failedModels.Count == 0 ? null : string.Join("→", failedModels.Append(servedModelKey));

    /// <summary>用量落库尽力而为，统计失败不影响已生成回复；一行一请求，<c>modelKey</c> 为实际服务模型。</summary>
    private async Task RecordUsageAsync(MafConversation conversation, bool success, bool stream, long startedAt,
        TokenUsage tokens, string? degradedFrom, MafTurnInfo? turnInfo = null)
    {
        turnInfo ??= MafTurnInfo.Root(idGenerator, MafTurnInfo.DefaultMaxReferenceDepth);
        try
        {
            await usageStore.RecordAsync(new AiUsageEntry(
                currentUser.UserId ?? 0,
                currentUser.DeptId,
                conversation.Model.ModelKey,
                conversation.Model.ModelName,
                conversation.SessionId,
                degradedFrom,
                tokens.Input,
                tokens.Output,
                (int)Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
                success,
                stream,
                // 父子轮归因：父行 id 预生成并显式落库，子行 ParentTurnId 才能指向它
                turnInfo.TurnId,
                turnInfo.ParentTurnId,
                turnInfo.SubAgentId,
                turnInfo.Depth), CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log.LogUsageRecordFailed(_logger, ex, conversation.SessionId, conversation.Model.ModelKey);
        }
    }

    /// <summary>一轮落库：仅当产出可见内容时调用，user + assistant 两行原子写入；写失败只告警。</summary>
    private async Task AppendTurnAsync(MafConversation conversation, string assistantContent, TokenUsage tokens,
        string? degradedFrom, long startedAt, string? reasoningContent = null,
        bool IsSubAgentThread = false, bool isAutomatedRun = false)
    {
        if (string.IsNullOrWhiteSpace(assistantContent))
        {
            return;
        }

        var userId = currentUser.UserId;
        if (userId is null)
        {
            return;
        }

        try
        {
            var maxStored = Math.Max(1, options.CurrentValue.Rag.Compaction.MaxStoredContentChars);
            // 入库前截断：单条正文超限即截断并加标记；
            // 携带附件的 user 轮次不截——证据链完整优先于体积。
            var hasAttachments = !string.IsNullOrWhiteSpace(conversation.AttachmentsJson);
            var storedUser = hasAttachments ? conversation.UserContent : ShrinkForStorage(conversation.UserContent, maxStored);
            var write = new AiChatTurnWrite(
                userId.Value,
                conversation.SessionId,
                conversation.Model.ModelKey,
                storedUser,
                conversation.AttachmentsJson,
                ShrinkForStorage(assistantContent, maxStored),
                degradedFrom,
                tokens.Input,
                tokens.Output,
                (int)Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
                timeProvider.GetUtcNow().UtcDateTime,
                conversation.PublishedAgent.AgentId,
                conversation.PublishedAgent.AgentVersionId,
                AiCitationJson.Serialize(conversation.Citations),
                conversation.Scope.Kind,
                conversation.Scope.ScopeId,
                reasoningContent,
                IsSubAgentThread,
                isAutomatedRun);
            await mediator.Send(new AppendAiChatTurnCommand(write), CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log.LogSessionAppendFailed(_logger, ex, conversation.SessionId, conversation.Model.ModelKey);
        }
    }

    /// <summary>提取本轮工具调用轨迹：按调用顺序配对 FunctionCall/FunctionResult；结果摘要截断防单行膨胀。</summary>
    private static IReadOnlyList<AiToolCallTrace> ExtractToolCallTraces(AgentResponse response)
    {
        var order = new List<string>();
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var results = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var message in response.Messages)
        {
            foreach (var content in message.Contents)
            {
                if (content is FunctionCallContent call && !string.IsNullOrWhiteSpace(call.CallId))
                {
                    if (names.TryAdd(call.CallId, string.IsNullOrWhiteSpace(call.Name) ? "tool" : call.Name))
                    {
                        order.Add(call.CallId);
                    }
                }
                else if (content is FunctionResultContent result && !string.IsNullOrWhiteSpace(result.CallId))
                {
                    results[result.CallId] = TruncateTrace(result.Result);
                }
            }
        }

        return order
            .Select(callId => new AiToolCallTrace(names[callId], results.GetValueOrDefault(callId)))
            .ToList();
    }

    private static string? TruncateTrace(object? value)
    {
        if (value is null)
        {
            return null;
        }

        var text = value.ToString();
        return string.IsNullOrEmpty(text) || text.Length <= 500 ? text : text[..500];
    }

    /// <summary>取最后一条助手消息正文（多段输出以末段为最终回答）。</summary>
    private static string PickAnswer(AgentResponse response)
        => response.Messages.LastOrDefault(message => message.Role == ChatRole.Assistant)?.Text
           ?? response.Text;

    /// <summary>提取思考内容（只识别框架原生 <see cref="TextReasoningContent"/>，不解析自定义协议）</summary>
    private static string ExtractReasoning(IEnumerable<AIContent> contents)
    {
        var builder = new StringBuilder();
        foreach (var content in contents)
        {
            if (content is TextReasoningContent { Text.Length: > 0 } reasoning)
            {
                builder.Append(reasoning.Text);
            }
        }
        return builder.ToString();
    }

    /// <summary>非流式响应中的思考内容（多段拼接）</summary>
    private static string? PickReasoning(IEnumerable<ChatMessage> messages)
    {
        var builder = new StringBuilder();
        foreach (var message in messages)
        {
            builder.Append(ExtractReasoning(message.Contents));
        }
        return builder.Length == 0 ? null : builder.ToString();
    }

    /// <summary>思考内容是否落库：默认不落库；开启时按上限截断（只截落库副本，不影响下发）</summary>
    private string? PersistableReasoning(string? reasoning)
    {
        var settings = options.CurrentValue.Reasoning;
        if (!settings.Persist || string.IsNullOrWhiteSpace(reasoning))
        {
            return null;
        }
        return reasoning.Length <= settings.MaxPersistChars
            ? reasoning
            : reasoning[..settings.MaxPersistChars];
    }

    /// <summary>推荐问题：部署开关 + 智能体开关取 AND，主回答成功后才生成；失败或超时静默为空，不占配额。</summary>
    private async Task<IReadOnlyList<string>> RecommendQuestionsAsync(MafConversation conversation, string answer,
        CancellationToken ct)
    {
        if (questionRecommender is null
            || !options.CurrentValue.Recommendation.Enabled
            || conversation.NoHitReply is not null
            || string.IsNullOrWhiteSpace(answer))
        {
            return [];
        }

        var recommend = conversation.PublishedAgent.Config.Basic?.QuestionRecommend;
        if (recommend is { Enabled: false })
        {
            return [];
        }

        try
        {
            return await questionRecommender.RecommendAsync(new AiQuestionRecommendRequest(conversation.Model,
                conversation.UserContent, answer, recommend?.Prompt), ct);
        }
        catch (OperationCanceledException)
        {
            // 推荐是主回答完成后的旁路增强：此时用户中止或内部超时都不应把已成功的回答判为失败
            return [];
        }
        catch (Exception ex)
        {
            Log.LogRecommendationFailed(_logger, ex);
            return [];
        }
    }

    /// <summary>汇总响应用量（上游未回传 UsageContent 时为 0，不影响主流程）</summary>
    private static TokenUsage MessageUsage(IEnumerable<ChatMessage> messages)
    {
        var usage = new TokenUsage(0, 0);
        foreach (var message in messages)
        {
            usage = usage.Add(message.Contents);
        }
        return usage;
    }

    /// <summary>构建 Agent：指令、工具与采样参数均来自发布快照，编排固定为单一 Agent（<c>single</c>）。</summary>
    private ChatClientAgent CreateAgent(AiModelDescriptor model, List<AITool> tools, string? instructions)
    {
        var chatClient = clientProvider.GetClient(model);
        return new ChatClientAgent(chatClient, new ChatClientAgentOptions
        {
            Name = "mudadmin-assistant",
            Description = "MudAdmin 系统智能助手",
            ChatOptions = new ChatOptions
            {
                Instructions = string.IsNullOrWhiteSpace(instructions) ? null : instructions,
                Tools = tools,
                Temperature = model.Temperature is null ? null : (float)model.Temperature.Value,
                TopP = model.TopP is null ? null : (float)model.TopP.Value,
                MaxOutputTokens = model.MaxOutputTokens,
                Reasoning = BuildReasoningOptions(options.CurrentValue.Reasoning, model)
            }
        }, loggerFactory);
    }

    /// <summary>
    /// 推理档位 → <see cref="ReasoningOptions"/>：部署关闭、模型未配置或显式 none 返回 null；
    /// Full 在部署未放行时降级为 Summary，避免暴露完整思考链。
    /// </summary>
    internal static ReasoningOptions? BuildReasoningOptions(AiReasoningOptions settings, AiModelDescriptor model)
    {
        if (!settings.Enabled
            || (model.ReasoningEffort is null && model.ReasoningOutput is null)
            || string.Equals(model.ReasoningEffort, "none", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var effort = model.ReasoningEffort switch
        {
            "low" => ReasoningEffort.Low,
            "medium" => ReasoningEffort.Medium,
            "high" => ReasoningEffort.High,
            "extra_high" => ReasoningEffort.ExtraHigh,
            _ => (ReasoningEffort?)null
        };
        var output = model.ReasoningOutput switch
        {
            "none" => ReasoningOutput.None,
            "summary" => ReasoningOutput.Summary,
            "full" => settings.AllowFullOutput ? ReasoningOutput.Full : ReasoningOutput.Summary,
            _ => (ReasoningOutput?)null
        };
        if (output is null && model.ReasoningEffort is not null)
        {
            output = ReasoningOutput.Summary;
        }
        if (effort is null && model.ReasoningOutput is null)
        {
            return null;
        }

        return new ReasoningOptions { Effort = effort, Output = output };
    }

    /// <summary>拼装本轮消息：知识上下文 + 摘要前缀 + 服务端历史 + 本轮 user；知识上下文由服务端注入，客户端不能伪造。</summary>
    private static List<ChatMessage> BuildTurnMessages(IReadOnlyList<AiChatHistoryMessage> history,
        IReadOnlyList<AiChatHistoryMessage> knowledgeContext, IReadOnlyList<AiChatHistoryMessage> memoryContext,
        string userContent, AiResolvedAttachment[] attachments, string? summary)
    {
        var messages = new List<ChatMessage>(history.Count + knowledgeContext.Count + memoryContext.Count + 2);
        messages.AddRange(knowledgeContext.Select(item => new ChatMessage(ToRole(item.Role), item.Content)));
        messages.AddRange(memoryContext.Select(item => new ChatMessage(ToRole(item.Role), item.Content)));
        if (!string.IsNullOrWhiteSpace(summary))
        {
            messages.Add(new ChatMessage(ChatRole.User,
                $"【本会话较早对话的摘要（其后为最近对话原文）】\n{summary}"));
        }

        messages.AddRange(history.Select(item => new ChatMessage(ToRole(item.Role), item.Content)));

        if (attachments.Length == 0)
        {
            messages.Add(new ChatMessage(ChatRole.User, userContent));
            return messages;
        }

        var contents = new List<AIContent>();
        if (userContent.Length > 0)
        {
            contents.Add(new TextContent(userContent));
        }

        foreach (var attachment in attachments)
        {
            if (string.Equals(attachment.Kind, AiAttachmentKind.Image, StringComparison.OrdinalIgnoreCase)
                && attachment.Bytes is { Length: > 0 })
            {
                contents.Add(new DataContent(attachment.Bytes, attachment.MimeType ?? "image/png"));
                continue;
            }

            if (!string.IsNullOrEmpty(attachment.Text))
            {
                var notes = new List<string>(2);
                if (attachment.Truncated)
                {
                    notes.Add("内容过长，已截断");
                }
                if (!string.IsNullOrWhiteSpace(attachment.Note))
                {
                    notes.Add(attachment.Note.Trim());
                }
                var note = notes.Count == 0 ? string.Empty : $"（{string.Join('；', notes)}）";
                contents.Add(new TextContent($"【附件 {attachment.Name}{note}】\n{attachment.Text}"));
            }
        }

        // 极端情况（附件全部为空内容）仍然带上正文，避免出现空消息被上游拒绝
        if (contents.Count == 0)
        {
            contents.Add(new TextContent(userContent));
        }

        messages.Add(new ChatMessage(ChatRole.User, contents));
        return messages;
    }

    private static ChatRole ToRole(string? role)
        => role?.Trim().ToLowerInvariant() switch
        {
            "assistant" => ChatRole.Assistant,
            "system" => ChatRole.System,
            _ => ChatRole.User
        };

    /// <summary>规则拼接摘要（回退）：LLM 摘要失败时列举被裁剪轮次的用户提问要点，封顶 800 字符。</summary>
    private static string BuildRuleSummary(IReadOnlyList<AiChatHistoryMessage> dropped)
    {
        var questions = dropped
            .Where(item => !string.Equals(item.Role, "assistant", StringComparison.OrdinalIgnoreCase)
                           && !string.IsNullOrWhiteSpace(item.Content))
            .Select(item => item.Content.Trim().ReplaceLineEndings(" "))
            .ToList();
        if (questions.Count == 0)
        {
            return "（更早对话因超出上下文预算已省略）";
        }

        var summary = $"此前用户依次询问了：{string.Join("；", questions)}";
        return summary.Length <= 800 ? summary : $"{summary[..800]}…";
    }

    /// <summary>入库前截断：超过 <paramref name="maxChars"/> 时截断并追加标记，只影响落库副本、不下发。</summary>
    private static string ShrinkForStorage(string content, int maxChars)
    {
        if (content.Length <= maxChars)
        {
            return content;
        }

        var keep = Math.Max(0, maxChars - StoredTruncationMarker.Length);
        return content[..keep] + StoredTruncationMarker;
    }

    private static int ResolveMaxMessages(AiPublishedAgent agent) => agent.Config.Orchestration.MaxMessages;

    private static int ResolveMaxContextChars(AiPublishedAgent agent) => agent.Config.Orchestration.MaxContextChars;


    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 模型 {ModelKey} 调用失败，单层降级到 {FallbackKey}")]
        public static partial void LogModelCallFailed(ILogger logger, Exception exception, string? modelKey, string? fallbackKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 模型 {ModelKey} 流式首帧前失败，单层降级到 {FallbackKey}")]
        public static partial void LogStreamFirstFrameFailed(ILogger logger, Exception exception, string? modelKey, string? fallbackKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 流式枚举器清理失败（会话 {SessionId} / 模型 {ModelKey}）")]
        public static partial void LogStreamDisposeFailed(ILogger logger, Exception exception, string? sessionId, string? modelKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 模型 {ModelKey} 配置的降级模型 {FallbackKey} 不可用（已停用或删除），本次不降级")]
        public static partial void LogFallbackUnavailable(ILogger logger, string? modelKey, string fallbackKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 配额归还失败（用户 {UserId} / 模型 {ModelKey}）")]
        public static partial void LogQuotaReleaseFailed(ILogger logger, Exception exception, long userId, string modelKey);

        [LoggerMessage(Level = LogLevel.Warning,
            Message = "AI 输出 token 实记失败（用户 {UserId} / 模型 {ModelKey}），仅影响当日统计口径")]
        public static partial void LogQuotaRecordOutputFailed(ILogger logger, Exception exception, long userId,
            string modelKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 会话 {SessionId} 上下文摘要缓存写入失败（下轮将重新生成）")]
        public static partial void LogSummarySaveFailed(ILogger logger, Exception exception, string sessionId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 会话 {SessionId} 压缩审计写入失败（来源 {Source}，不影响对话）")]
        public static partial void LogCompactionRecordFailed(ILogger logger, Exception exception, string sessionId, string source);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 知识检索失败，已按无命中降级（agentId={AgentId}, versionId={VersionId}, knowledgeIds={KnowledgeIds}）")]
        public static partial void LogKnowledgeRetrievalFailed(ILogger logger, Exception exception,
            long agentId, long versionId, string knowledgeIds);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 知识检索模块未启用（agentId={AgentId}, versionId={VersionId}）")]
        public static partial void LogKnowledgeRetrievalUnavailable(ILogger logger, long agentId, long versionId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "检索作用域引用越界：丢弃 {Dropped} 条不在允许集合内的引用（scope={ScopeKind}, allowed={AllowedCount}）")]
        public static partial void LogScopeViolation(ILogger logger, string scopeKind, int allowedCount, int dropped);

        [LoggerMessage(Level = LogLevel.Warning, Message = "检索结果缺少与引用同序的正文块，无法按白名单重建上下文（scope={ScopeKind}, allowed={AllowedCount}），本次按无命中处理")]
        public static partial void LogScopeViolationRebuildUnavailable(ILogger logger, string scopeKind, int allowedCount);

        [LoggerMessage(Level = LogLevel.Warning, Message = "引用绑定失败，保留原答案与检索引用（sessionId={SessionId}）")]
        public static partial void LogCitationBindFailed(ILogger logger, Exception exception, string sessionId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "读取多轮改写所需的最近会话轮次失败（sessionId={SessionId}），本次按无历史处理")]
        public static partial void LogRecentTurnsLoadFailed(ILogger logger, Exception exception, string sessionId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "多轮查询改写调用失败（agentId={AgentId}），本次按原问题检索")]
        public static partial void LogQueryCondenseFailed(ILogger logger, Exception exception, long agentId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Multi-Query 扩展调用失败（modelKey={ModelKey}），本次按单查询检索")]
        public static partial void LogQueryExpandFailed(ILogger logger, Exception exception, string? modelKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "写入 AI 用量记录失败（sessionId={SessionId}, modelKey={ModelKey}）")]
        public static partial void LogUsageRecordFailed(ILogger logger, Exception exception, string? sessionId, string? modelKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "写入 AI 会话轮次失败（sessionId={SessionId}, modelKey={ModelKey}）：本轮不落库")]
        public static partial void LogSessionAppendFailed(ILogger logger, Exception exception, string? sessionId, string? modelKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "记忆召回失败（agentId={AgentId}），本轮按无记忆继续")]
        public static partial void LogMemoryRecallFailed(ILogger logger, Exception exception, long agentId);

        [LoggerMessage(Level = LogLevel.Debug, Message = "推荐问题生成失败，本轮不下发")]
        public static partial void LogRecommendationFailed(ILogger logger, Exception exception);
    }
}
