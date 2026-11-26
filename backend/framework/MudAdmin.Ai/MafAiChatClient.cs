using System.Diagnostics;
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
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.Ai;

/// <summary>
/// 基于 Microsoft Agent Framework 的聊天实现（docs/ai-assistant-remediation-plan.md ADR-02/ADR-07）：
/// 每轮按 <c>modelKey</c> 从 <see cref="IAiModelRegistry"/> 解析模型，用 <see cref="ChatClientAgent"/> 承载
/// 「指令 + AIFunction 工具 + 模型调用」；<b>历史由服务端会话库提供</b>，Agent 会话不再序列化到 Redis。
/// <para>
/// 每轮只接受 1 条 user 消息（ADR-01）：库内历史是唯一上下文，客户端不能伪造 assistant/system。
/// 上下文按"最近 N 轮 + 字符预算"裁剪；模型变更或超过活跃窗口时重置并向流式前端下发一次 phase 帧。
/// </para>
/// <para>
/// 写入口径（ADR-07）：先把增量累积在内存，产出可见内容后经
/// <see cref="AppendAiChatTurnCommand"/> 一次性写 user + assistant 两行；失败/零产出不落库，
/// 用户中止且已有增量则保存部分内容。写失败只告警，不影响已生成的回复。
/// </para>
/// <para>
/// P3 治理增强保持不变：
/// <list type="bullet">
/// <item><b>配额</b>：调用前按"每用户每模型每日次数"校验（<c>daily_quota=0</c> 不限），超限直接报业务错误，<b>不</b>降级；</item>
/// <item><b>降级</b>：仅在<b>调用阶段</b>失败（连接/超时/上游 5xx/鉴权）且<b>首字节前</b>发生时，单层降级到
/// <c>fallback_model_key</c>；配置阶段失败（缺密钥/端点非法）直报，不掩盖配置问题；</item>
/// <item><b>用量</b>：每轮一行写入 <c>sys_ai_usage</c>（token/耗时/成败/降级来源），写失败只告警。</item>
/// </list>
/// </para>
/// </summary>
public sealed partial class MafAiChatClient(
    IAiModelRegistry modelRegistry,
    IAiChatClientProvider clientProvider,
    AiToolCatalog toolCatalog,
    IAiChatSessionStore sessionStore,
    IAiUsageStore usageStore,
    IAiQuotaReserver quotaReserver,
    IAiContentMasker contentMasker,
    IAiContextSummarizer summarizer,
    IAiAttachmentContentLoader attachmentLoader,
    IAiUserPreferenceStore preferenceStore,
    ICurrentUser currentUser,
    IMediator mediator,
    TimeProvider timeProvider,
    IOptionsMonitor<AiOptions> options,
    ILoggerFactory loggerFactory) : IAiChatClient, IAiChatStreamClient
{
    /// <summary>单条消息最大字符数（入参上限，防止超长内容直接打爆上游上下文）</summary>
    private const int MaxMessageChars = 8000;

    /// <summary>历史字符预算下限（预算再小也至少带上一轮，避免"完全失忆"）</summary>
    private const int MinHistoryChars = 2000;

    private readonly ILogger _logger = loggerFactory.CreateLogger<MafAiChatClient>();

    public async Task<AiChatReply> ChatAsync(AiChatRequest request, CancellationToken ct = default)
    {
        var startedAt = Stopwatch.GetTimestamp();
        MafConversation? conversation = null;
        string? degradedFrom = null;
        var tokens = new TokenUsage(0, 0);
        var success = false;
        // "是否真的触达了模型"：配置错误/配额拒绝不写用量行（否则拒一次记一行，配额会被自己越锁越死）
        var attempted = false;

        try
        {
            // 配置阶段失败（缺密钥/端点非法）不降级：那是在掩盖配置问题，必须让管理员看到
            conversation = await PrepareAsync(request, null, ct);
            var reserved = new List<string>();
            await ReserveQuotaAsync(conversation.Model, reserved, ct);
            attempted = true;

            try
            {
                var response = await conversation.Agent.RunAsync(conversation.Messages, conversation.Session,
                    cancellationToken: ct);
                tokens = MessageUsage(response.Messages);
                success = true;
                var answer = await contentMasker.MaskAsync(PickAnswer(response), ct);
                await AppendTurnAsync(conversation, answer, tokens, degradedFrom, startedAt);
                return new AiChatReply(conversation.SessionId, answer, conversation.Model.ModelName,
                    conversation.Model.ModelKey, degradedFrom);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                var fallback = await ResolveFallbackAsync(conversation.Model, ct);
                if (fallback is null)
                {
                    throw;
                }

                Log.LogModelCallFailed(_logger, ex, conversation.Model.ModelKey, fallback.ModelKey);

                // 主模型失败：归还其预留（失败调用不计配额，E-7），再降级重投
                await ReleaseReservedAsync(reserved);
                degradedFrom = conversation.Model.ModelKey;
                conversation = await PrepareAsync(request, fallback, ct);
                await ReserveQuotaAsync(conversation.Model, reserved, ct);

                var response = await conversation.Agent.RunAsync(conversation.Messages, conversation.Session,
                    cancellationToken: ct);
                tokens = MessageUsage(response.Messages);
                success = true;
                var answer = await contentMasker.MaskAsync(PickAnswer(response), ct);
                await AppendTurnAsync(conversation, answer, tokens, degradedFrom, startedAt);
                return new AiChatReply(conversation.SessionId, answer, conversation.Model.ModelName,
                    conversation.Model.ModelKey, degradedFrom);
            }
            finally
            {
                if (!success)
                {
                    await ReleaseReservedAsync(reserved);
                }
            }
        }
        finally
        {
            if (conversation is not null && attempted)
            {
                await RecordUsageAsync(conversation, success, stream: false, startedAt, tokens, degradedFrom);
            }
        }
    }

    public async IAsyncEnumerable<AiChatStreamChunk> ChatStreamAsync(AiChatRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var startedAt = Stopwatch.GetTimestamp();
        string? degradedFrom = null;
        var tokens = new TokenUsage(0, 0);
        var completed = false;
        var reserved = new List<string>();

        var conversation = await PrepareAsync(request, null, ct);
        await ReserveQuotaAsync(conversation.Model, reserved, ct);
        // E-6：流式回复按滑窗增量掩码（跨帧词不漏掩码）；掩码后的文本同时用于下发与落库
        var mask = await contentMasker.StartAsync(ct);

        // 上下文重置提示（模型变更/超过活跃窗口）：一次性 phase 帧，前端展示后继续正常流式
        if (conversation.ContextReset)
        {
            yield return new AiChatStreamChunk(conversation.SessionId, string.Empty, false,
                conversation.Model.ModelKey, null, "context_reset", "上下文已重置");
        }

        // 首字节前的失败可以整体重投到降级模型；一旦下发过增量就不再换模型（避免"半句话换人"）。
        // 这一段必须在第一个 yield 之前，才能用 try/catch（迭代器不允许在含 catch 的 try 里 yield）。
        var updates = await OpenStreamAsync(conversation, ct).ConfigureAwait(false);
        if (updates.Exception is not null)
        {
            var fallback = await ResolveFallbackAsync(conversation.Model, ct);
            if (fallback is null)
            {
                // 已触达模型但首帧前失败：归还预留 + 落一条失败用量，再原样抛出（保留原始堆栈）
                await ReleaseReservedAsync(reserved);
                await RecordUsageAsync(conversation, false, stream: true, startedAt, tokens, null);
                ExceptionDispatchInfo.Capture(updates.Exception).Throw();
                yield break;
            }

            Log.LogStreamFirstFrameFailed(_logger, updates.Exception, conversation.Model.ModelKey, fallback.ModelKey);

            await ReleaseReservedAsync(reserved);
            degradedFrom = conversation.Model.ModelKey;
            conversation = await PrepareAsync(request, fallback, ct);
            await ReserveQuotaAsync(conversation.Model, reserved, ct);
            updates = await OpenStreamAsync(conversation, ct).ConfigureAwait(false);
            if (updates.Exception is not null)
            {
                await ReleaseReservedAsync(reserved);
                await RecordUsageAsync(conversation, false, stream: true, startedAt, tokens, degradedFrom);
                ExceptionDispatchInfo.Capture(updates.Exception).Throw();
                yield break;
            }
        }

        var enumerator = updates.Enumerator!;
        // 累积可见输出：用户中止时若已有增量，也要按"部分内容"落库（ADR-07）
        var answer = new StringBuilder();
        try
        {
            if (updates.HasCurrent)
            {
                var pending = new List<AiChatStreamChunk>();
                var matchedAnswerAgent = false;
                do
                {
                    var update = enumerator.Current;
                    tokens = tokens.Add(update.Contents);

                    if (!string.IsNullOrEmpty(update.Text))
                    {
                        // E-6：增量过滑窗，可能返回空串（仍在词边界窗口内）
                        var text = mask.Push(update.Text);
                        if (text.Length > 0)
                        {
                            var chunk = new AiChatStreamChunk(conversation.SessionId, text, false,
                                conversation.Model.ModelKey, degradedFrom);
                            if (conversation.AnswerAgentId is null
                                || string.Equals(update.AgentId, conversation.AnswerAgentId,
                                    StringComparison.Ordinal))
                            {
                                matchedAnswerAgent = true;
                                answer.Append(text);
                                yield return chunk;
                            }
                            else
                            {
                                pending.Add(chunk);
                            }
                        }
                    }
                } while (await enumerator.MoveNextAsync());

                if (!matchedAnswerAgent)
                {
                    foreach (var chunk in pending)
                    {
                        answer.Append(chunk.Delta);
                        yield return chunk;
                    }
                }
            }

            // 冲刷词边界窗口内的残余文本（无残余返回空串）
            var tail = mask.Flush();
            if (tail.Length > 0)
            {
                answer.Append(tail);
                yield return new AiChatStreamChunk(conversation.SessionId, tail, false,
                    conversation.Model.ModelKey, degradedFrom);
            }

            completed = true;
        }
        finally
        {
            await enumerator.DisposeAsync();
            // 客户端 abort（ct 已取消）时同样保存：用 None，且仅在有可见输出时写入
            await AppendTurnAsync(conversation, answer.ToString(), tokens, degradedFrom, startedAt);
            await RecordUsageAsync(conversation, completed, stream: true, startedAt, tokens, degradedFrom);
            // E-7：流失败且零产出时归还预留（部分产出视为已服务，不归还）
            if (!completed && answer.Length == 0)
            {
                await ReleaseReservedAsync(reserved);
            }
        }

        yield return new AiChatStreamChunk(conversation.SessionId, string.Empty, true,
            conversation.Model.ModelKey, degradedFrom);
    }

    /// <summary>
    /// 打开一次流式迭代并预先取到第一个增量：把"首字节前失败"抽成可判断的结果，
    /// 使降级逻辑能在第一个 <c>yield</c> 之前完成（迭代器不允许 yield 到含 catch 的 try 里）。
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
    /// 一次对话的运行时上下文（模型 + Agent + 无状态会话 + 待发送消息 + 本轮原始输入）：
    /// <see cref="AnswerAgentId"/> 仅多智能体模式有值，用于流式过滤「规划 Agent」的增量；
    /// <see cref="UserContent"/>/<see cref="AttachmentsJson"/> 供产出后一次性落库。
    /// </summary>
    private sealed record MafConversation(
        string SessionId,
        AiModelDescriptor Model,
        AIAgent Agent,
        AgentSession Session,
        List<ChatMessage> Messages,
        string? AnswerAgentId,
        string UserContent,
        string? AttachmentsJson,
        bool ContextReset);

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
    /// 准备模型、Agent 与会话（模型解析失败直接抛业务异常，不静默回落）。
    /// <paramref name="model"/> 非空时直接使用（降级重投用），否则按请求的 modelKey 解析。
    /// </summary>
    private async Task<MafConversation> PrepareAsync(AiChatRequest request, AiModelDescriptor? model,
        CancellationToken ct)
    {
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

        // 服务端历史是唯一真相（ADR-01）：每轮只能提交 1 条 user，客户端不得伪造 assistant/system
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

        model ??= await modelRegistry.ResolveAsync(request.ModelKey, ct);

        // 附件护栏（ADR-08/ADR-12）：总开关 → 显式同意 → 视觉能力 → 归属/体积/抽取（由 loader 校验）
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

            // 无视觉能力的模型带图片：显式拒绝（不静默剥离，符合"降级必须可见"原则）
            if (attachments.Any(attachment => attachment.IsImage) && !model.SupportsVision)
            {
                throw new ServiceException("该模型不支持图片输入，请切换支持视觉的模型或移除图片");
            }

            resolvedAttachments = (await attachmentLoader.LoadAsync(attachmentUserId, attachments, ct)).ToArray();
        }

        // 工具集：模型声明不支持工具时不挂任何工具（含外部 MCP），避免上游直接报错；
        // 可见性统一由 AiToolCatalog 裁决（业务工具默认拒绝，超管旁路，内置/MCP 恒可见）
        var allTools = new List<AITool>();
        if (model.SupportsTools)
        {
            allTools.AddRange(await toolCatalog.GetVisibleFunctionsAsync(currentUser.IsAdmin, RoleIds(currentUser), ct));
        }

        var (tools, instructions) = SelectProfile(settings, model, request.Messages, allTools);
        var (agent, answerAgentId) = CreateAgent(settings, model, tools, instructions);

        // 前端传入的会话序号必须与删除端点同口径校验（限长、不含 ':'），否则可拼接出越权键
        if (!string.IsNullOrWhiteSpace(request.SessionId) && !AiSessionKeys.IsValid(request.SessionId))
        {
            throw new DomainException("会话标识不合法");
        }

        var sessionId = string.IsNullOrWhiteSpace(request.SessionId)
            ? Guid.NewGuid().ToString("N")
            : request.SessionId.Trim();

        // 历史来自服务端库（按用户过滤）；模型变更或超过活跃窗口时返回空历史 + 重置标记
        var userId = currentUser.UserId ?? 0;
        var maxTurns = Math.Max(1, Math.Max(2, settings.MaxMessages) / 2);
        var maxChars = Math.Max(MinHistoryChars, MaxMessageChars * Math.Min(4, maxTurns));
        var context = await sessionStore.FindContextAsync(userId, sessionId, model.ModelKey,
            null, null, timeProvider.GetUtcNow().UtcDateTime,
            TimeSpan.FromMinutes(Math.Max(1, settings.SessionTtlMinutes)),
            maxTurns, maxChars, ct);
        // E-5 摘要压缩：有被裁剪的历史时并入摘要前缀。
        // 库内摘要命中直接复用；否则调 LLM（成功则落库缓存），失败回退规则拼接（不落库，每次重算）。
        var history = context?.Messages ?? Array.Empty<AiChatHistoryMessage>();
        string? summary = null;
        if (context is { ContextReset: false, DroppedThroughSeq: > 0 }
            && context.Dropped is { Count: > 0 } droppedTurns)
        {
            summary = context.CachedSummary;
            if (summary is null)
            {
                var llmSummary = await summarizer.SummarizeAsync(model, droppedTurns, ct);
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
        }

        // Agent 每轮无状态：会话对象只承载本轮工具调用状态，上下文完全由服务端历史 + 本轮输入拼装
        var session = await agent.CreateSessionAsync(ct);
        return new MafConversation(sessionId, model, agent, session,
            BuildTurnMessages(history, userContent, resolvedAttachments, summary), answerAgentId, userContent,
            AiAttachmentJson.Serialize(attachments), ContextReset: context is { ContextReset: true });
    }

    /// <summary>
    /// 每用户每日配额（<c>daily_quota</c>，0 = 不限）：E-7 改为 Redis 原子预扣（<see cref="IAiQuotaReserver"/>），
    /// 消除"先查后判"的并发超卖。超限是确定性拒绝，<b>不</b>走降级——否则"配额用完"会静默换成另一个模型。
    /// </summary>
    private async Task ReserveQuotaAsync(AiModelDescriptor model, List<string> reserved, CancellationToken ct)
    {
        if (model.DailyQuota <= 0)
        {
            return;
        }

        var userId = currentUser.UserId ?? 0;
        if (!await quotaReserver.TryReserveAsync(userId, model.ModelKey, model.DailyQuota, ct))
        {
            throw new AiChatException(AiChatErrorCodes.QuotaExceeded,
                $"模型「{model.DisplayName}」今日调用已达上限（{model.DailyQuota} 次），请明天再试或切换其他模型");
        }

        reserved.Add(model.ModelKey);
    }

    /// <summary>归还预扣（失败调用不计配额；归还失败只告警，不影响主流程）</summary>
    private async Task ReleaseReservedAsync(List<string> reserved)
    {
        var userId = currentUser.UserId ?? 0;
        foreach (var modelKey in reserved)
        {
            try
            {
                await quotaReserver.ReleaseAsync(userId, modelKey, CancellationToken.None);
            }
            catch (Exception ex)
            {
                Log.LogQuotaReleaseFailed(_logger, ex, userId, modelKey);
            }
        }

        reserved.Clear();
    }

    /// <summary>当前用户角色 ID（工具授权按角色命中；未登录返回空集合）</summary>
    private static long[] RoleIds(ICurrentUser currentUser)
        => currentUser.LoginUser?.Roles.Select(role => role.RoleId).Distinct().ToArray() ?? [];

    /// <summary>
    /// 入参白名单与上限（ADR-01 / A-1 / A-2）：
    /// 角色只允许 user/assistant（拒绝 system 注入），单条限 <see cref="MaxMessageChars"/>，
    /// 条数不超过全局 <see cref="AiOptions.MaxMessages"/>。
    /// </summary>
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

    /// <summary>降级目标：已配置、仍存在且启用（停用/删除即视为没有降级链，绝不回落到不可用模型）</summary>
    private async Task<AiModelDescriptor?> ResolveFallbackAsync(AiModelDescriptor model, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(model.FallbackModelKey))
        {
            return null;
        }

        var fallback = await modelRegistry.FindAsync(model.FallbackModelKey, ct);
        if (fallback is null || !string.Equals(fallback.ModelType, AiModelTypes.Chat, StringComparison.OrdinalIgnoreCase))
        {
            Log.LogFallbackUnavailable(_logger, model.ModelKey, model.FallbackModelKey);
            return null;
        }

        return fallback;
    }

    /// <summary>
    /// 用量落库：<b>尽力而为</b>——统计失败绝不影响已经生成的回复。
    /// 一次请求一行，<c>modelKey</c> 为实际服务模型（降级后即被降级到的模型），与配额口径一致。
    /// </summary>
    private async Task RecordUsageAsync(MafConversation conversation, bool success, bool stream, long startedAt,
        TokenUsage tokens, string? degradedFrom)
    {
        try
        {
            await usageStore.RecordAsync(new AiUsageEntry(
                currentUser.UserId ?? 0,
                conversation.Model.ModelKey,
                conversation.Model.ModelName,
                conversation.SessionId,
                degradedFrom,
                tokens.Input,
                tokens.Output,
                (int)Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
                success,
                stream), CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log.LogUsageRecordFailed(_logger, ex, conversation.SessionId, conversation.Model.ModelKey);
        }
    }

    /// <summary>
    /// 一轮落库（ADR-07）：仅当产出可见内容时调用；user + assistant 两行由命令管道原子写入。
    /// 写失败只告警——用户已经看到回复，不能因为落库失败把成功请求变成错误。
    /// </summary>
    private async Task AppendTurnAsync(MafConversation conversation, string assistantContent, TokenUsage tokens,
        string? degradedFrom, long startedAt)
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
            var write = new AiChatTurnWrite(
                userId.Value,
                conversation.SessionId,
                conversation.Model.ModelKey,
                conversation.UserContent,
                conversation.AttachmentsJson,
                assistantContent,
                degradedFrom,
                tokens.Input,
                tokens.Output,
                (int)Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
                timeProvider.GetUtcNow().UtcDateTime);
            await mediator.Send(new AppendAiChatTurnCommand(write), CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log.LogSessionAppendFailed(_logger, ex, conversation.SessionId, conversation.Model.ModelKey);
        }
    }

    /// <summary>多智能体模式会产出「规划 + 回答」两条助手消息，正文只取最后一条（最终回答）</summary>
    private static string PickAnswer(AgentResponse response)
        => response.Messages.LastOrDefault(message => message.Role == ChatRole.Assistant)?.Text
           ?? response.Text;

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

    /// <summary>
    /// 选择本次请求的「专家配置」（模型级指令优先于全局/专家指令）：
    /// <list type="bullet">
    /// <item>多智能体模式：走工作流的规划 + 回答，工具全量、指令由工作流决定；</item>
    /// <item>专家路由开启：按关键词选运维（全量工具）/ 通用（不挂工具，省 token）；</item>
    /// <item>默认：单 Agent + 指令 + 全量工具。</item>
    /// </list>
    /// </summary>
    private static (List<AITool> Tools, string? Instructions) SelectProfile(AiOptions settings,
        AiModelDescriptor model, IReadOnlyList<AiChatMessage> messages, List<AITool> allTools)
    {
        var baseInstructions = string.IsNullOrWhiteSpace(model.SystemPrompt) ? null : model.SystemPrompt;

        if (settings.UseMultiAgent || !settings.UseSpecialistRouting)
        {
            var instructions = baseInstructions
                               ?? (string.IsNullOrWhiteSpace(settings.SystemPrompt) ? null : settings.SystemPrompt);
            return (allTools, instructions);
        }

        var lastUserText = messages.LastOrDefault(message => !string.IsNullOrWhiteSpace(message.Content))?.Content;
        var intent = SpecialistRouter.Route(lastUserText, settings);
        return intent == SpecialistRouter.Ops
            ? (allTools, baseInstructions ?? settings.OpsPrompt)
            : ([], baseInstructions ?? settings.GeneralPrompt);
    }

    /// <summary>
    /// 构建 Agent：默认单 Agent（省一次模型调用）；<see cref="AiOptions.UseMultiAgent"/> 开启时
    /// 用 MAF Workflows 的顺序编排（规划 → 回答），两者共享同一 IChatClient 与工具集。
    /// </summary>
    private (AIAgent Agent, string? AnswerAgentId) CreateAgent(AiOptions settings, AiModelDescriptor model,
        List<AITool> tools, string? instructions)
    {
        var chatClient = clientProvider.GetClient(model);
        if (settings.UseMultiAgent)
        {
            return MultiAgentAssistantWorkflow.Create(chatClient, settings, tools, loggerFactory);
        }

        var agent = new ChatClientAgent(chatClient, new ChatClientAgentOptions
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
            }
        }, loggerFactory);

        return (agent, null);
    }

    /// <summary>
    /// 拼装本轮发送给模型的消息：摘要前缀（E-5）+ 服务端历史（已裁剪）+ 本轮 user。
    /// 历史首条由存储层保证是 user，避免"只有 assistant"的悬空上下文。
    /// 有附件时本轮 user 由多个内容块组成：正文 + 文本文档（带「附件」标记）+ 图片字节（DataContent）。
    /// </summary>
    private static List<ChatMessage> BuildTurnMessages(IReadOnlyList<AiChatHistoryMessage> history,
        string userContent, IReadOnlyList<AiResolvedAttachment> attachments, string? summary)
    {
        var messages = new List<ChatMessage>(history.Count + 2);
        if (!string.IsNullOrWhiteSpace(summary))
        {
            messages.Add(new ChatMessage(ChatRole.User,
                $"【本会话较早对话的摘要（其后为最近对话原文）】\n{summary}"));
        }

        messages.AddRange(history.Select(item => new ChatMessage(ToRole(item.Role), item.Content)));

        if (attachments.Count == 0)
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
                var note = attachment.Truncated ? "（内容过长，已截断）" : string.Empty;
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
            _ => ChatRole.User
        };

    /// <summary>
    /// 规则拼接摘要（E-5 回退）：LLM 摘要失败时列举被裁剪轮次的用户提问要点，封顶 800 字符。
    /// </summary>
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


    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 模型 {ModelKey} 调用失败，单层降级到 {FallbackKey}")]
        public static partial void LogModelCallFailed(ILogger logger, Exception exception, string? modelKey, string? fallbackKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 模型 {ModelKey} 流式首帧前失败，单层降级到 {FallbackKey}")]
        public static partial void LogStreamFirstFrameFailed(ILogger logger, Exception exception, string? modelKey, string? fallbackKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 模型 {ModelKey} 配置的降级模型 {FallbackKey} 不可用（已停用或删除），本次不降级")]
        public static partial void LogFallbackUnavailable(ILogger logger, string? modelKey, string fallbackKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 配额归还失败（用户 {UserId} / 模型 {ModelKey}）")]
        public static partial void LogQuotaReleaseFailed(ILogger logger, Exception exception, long userId, string modelKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 会话 {SessionId} 上下文摘要缓存写入失败（下轮将重新生成）")]
        public static partial void LogSummarySaveFailed(ILogger logger, Exception exception, string sessionId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "写入 AI 用量记录失败（sessionId={SessionId}, modelKey={ModelKey}）")]
        public static partial void LogUsageRecordFailed(ILogger logger, Exception exception, string? sessionId, string? modelKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "写入 AI 会话轮次失败（sessionId={SessionId}, modelKey={ModelKey}）：本轮不落库")]
        public static partial void LogSessionAppendFailed(ILogger logger, Exception exception, string? sessionId, string? modelKey);
    }
}
