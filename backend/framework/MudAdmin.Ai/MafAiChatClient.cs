using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Text.Json;

using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.Ai;

/// <summary>
/// 基于 Microsoft Agent Framework 的聊天实现（docs §5.8 / ai-config-remediation-plan §8 + P3）：
/// 每轮按 <c>modelKey</c> 从 <see cref="IAiModelRegistry"/> 解析模型，用 <see cref="ChatClientAgent"/> 承载
/// 「指令 + AIFunction 工具 + 模型调用」，会话状态经 <see cref="AIAgent.SerializeSessionAsync"/> 序列化后存 Redis。
/// <para>
/// 会话快照带模型绑定（<c>{ modelKey, state }</c>）：模型与本次解析结果不一致即新建会话，避免跨模型串味。
/// 快照写入放在 <c>finally</c> 且使用未取消的令牌——客户端 abort（B12）也要保住已生成的部分。
/// </para>
/// <para>
/// P3 治理增强（三条都在本类收口，避免散落到控制器）：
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
    IEnumerable<AIFunction> functions,
    IMcpClientToolSource mcpToolSource,
    ICacheStore cache,
    IAiUsageStore usageStore,
    ICurrentUser currentUser,
    IOptionsMonitor<AiOptions> options,
    ILoggerFactory loggerFactory) : IAiChatClient, IAiChatStreamClient
{
    private static readonly JsonSerializerOptions SessionJson = new(JsonSerializerDefaults.Web);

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
            await EnsureQuotaAsync(conversation.Model, ct);
            attempted = true;

            try
            {
                var response = await conversation.Agent.RunAsync(conversation.Messages, conversation.Session,
                    cancellationToken: ct);
                tokens = MessageUsage(response.Messages);
                success = true;
                return new AiChatReply(conversation.SessionId, PickAnswer(response), conversation.Model.ModelName,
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

                degradedFrom = conversation.Model.ModelKey;
                conversation = await PrepareAsync(request, fallback, ct);
                await EnsureQuotaAsync(conversation.Model, ct);

                var response = await conversation.Agent.RunAsync(conversation.Messages, conversation.Session,
                    cancellationToken: ct);
                tokens = MessageUsage(response.Messages);
                success = true;
                return new AiChatReply(conversation.SessionId, PickAnswer(response), conversation.Model.ModelName,
                    conversation.Model.ModelKey, degradedFrom);
            }
        }
        finally
        {
            if (conversation is not null && attempted)
            {
                await SaveSessionAsync(conversation, CancellationToken.None);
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

        var conversation = await PrepareAsync(request, null, ct);
        await EnsureQuotaAsync(conversation.Model, ct);

        // 首字节前的失败可以整体重投到降级模型；一旦下发过增量就不再换模型（避免"半句话换人"）。
        // 这一段必须在第一个 yield 之前，才能用 try/catch（迭代器不允许在含 catch 的 try 里 yield）。
        var updates = await OpenStreamAsync(conversation, ct).ConfigureAwait(false);
        if (updates.Exception is not null)
        {
            var fallback = await ResolveFallbackAsync(conversation.Model, ct);
            if (fallback is null)
            {
                // 已触达模型但首帧前失败：先落一条失败用量，再原样抛出（保留原始堆栈）
                await RecordUsageAsync(conversation, false, stream: true, startedAt, tokens, null);
                ExceptionDispatchInfo.Capture(updates.Exception).Throw();
                yield break;
            }

            Log.LogStreamFirstFrameFailed(_logger, updates.Exception, conversation.Model.ModelKey, fallback.ModelKey);

            degradedFrom = conversation.Model.ModelKey;
            conversation = await PrepareAsync(request, fallback, ct);
            await EnsureQuotaAsync(conversation.Model, ct);
            updates = await OpenStreamAsync(conversation, ct).ConfigureAwait(false);
            if (updates.Exception is not null)
            {
                await RecordUsageAsync(conversation, false, stream: true, startedAt, tokens, degradedFrom);
                ExceptionDispatchInfo.Capture(updates.Exception).Throw();
                yield break;
            }
        }

        var enumerator = updates.Enumerator!;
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
                        var chunk = new AiChatStreamChunk(conversation.SessionId, update.Text, false,
                            conversation.Model.ModelKey, degradedFrom);
                        if (conversation.AnswerAgentId is null
                            || string.Equals(update.AgentId, conversation.AnswerAgentId, StringComparison.Ordinal))
                        {
                            matchedAnswerAgent = true;
                            yield return chunk;
                        }
                        else
                        {
                            pending.Add(chunk);
                        }
                    }
                } while (await enumerator.MoveNextAsync());

                if (!matchedAnswerAgent)
                {
                    foreach (var chunk in pending)
                    {
                        yield return chunk;
                    }
                }
            }

            completed = true;
        }
        finally
        {
            await enumerator.DisposeAsync();
            // 客户端 abort（ct 已取消）时同样保存：用 None，否则缓存的 SetAsync 会立刻失败
            await SaveSessionAsync(conversation, CancellationToken.None);
            await RecordUsageAsync(conversation, completed, stream: true, startedAt, tokens, degradedFrom);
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
    /// 一次对话的运行时上下文（模型 + Agent + 会话 + 待发送消息 + 会话 id/缓存键）：
    /// <see cref="SessionKey"/> 按用户分区（ai:session:{userId}:{sessionId}），
    /// <see cref="AnswerAgentId"/> 仅多智能体模式有值，用于流式过滤「规划 Agent」的增量。
    /// </summary>
    private sealed record MafConversation(
        string SessionId,
        string SessionKey,
        AiModelDescriptor Model,
        AIAgent Agent,
        AgentSession Session,
        List<ChatMessage> Messages,
        string? AnswerAgentId);

    /// <summary>会话快照外层包装（模型绑定；旧格式/不一致一律视为新会话）</summary>
    private sealed record SessionEnvelope(string ModelKey, JsonElement State);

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
            throw new ServiceException("AI 能力未启用：请在「AI 模型配置」中启用一个模型");
        }
        if (request.Messages is not { Count: > 0 })
        {
            throw new DomainException("对话消息不能为空");
        }

        model ??= await modelRegistry.ResolveAsync(request.ModelKey, ct);

        // 工具集：模型声明不支持工具时不挂任何工具（含外部 MCP），避免上游直接报错
        var allTools = new List<AITool>();
        if (model.SupportsTools)
        {
            allTools.AddRange(functions.Cast<AITool>());
            allTools.AddRange(await mcpToolSource.GetToolsAsync(ct));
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

        // 会话键按用户分区：sessionId 来自前端，不加用户维度即可被他人续聊/清空（IDOR）
        var sessionKey = AiSessionKeys.Key(currentUser.UserId ?? 0, sessionId);
        var session = await LoadSessionAsync(agent, sessionKey, model.ModelKey, ct);

        return new MafConversation(sessionId, sessionKey, model, agent, session,
            BuildMessages(settings, model, request.Messages), answerAgentId);
    }

    /// <summary>
    /// 每用户每日配额（<c>daily_quota</c>，0 = 不限）：计数取自 sys_ai_usage 当日行数。
    /// 超限是确定性拒绝，<b>不</b>走降级——否则"配额用完"会静默换成另一个模型，用户无法理解。
    /// </summary>
    private async Task EnsureQuotaAsync(AiModelDescriptor model, CancellationToken ct)
    {
        if (model.DailyQuota <= 0)
        {
            return;
        }

        var userId = currentUser.UserId ?? 0;
        var used = await usageStore.CountTodayAsync(userId, model.ModelKey, ct);
        if (used >= model.DailyQuota)
        {
            throw new ServiceException(
                $"模型「{model.DisplayName}」今日调用已达上限（{model.DailyQuota} 次），请明天再试或切换其他模型");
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
        if (fallback is null)
        {
            Log.LogFallbackUnavailable(_logger, model.ModelKey, model.FallbackModelKey);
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

    /// <summary>保存会话快照：失败只告警（不影响本轮回复，用户可继续对话）</summary>
    private async Task SaveSessionAsync(MafConversation conversation, CancellationToken ct)
    {
        try
        {
            var state = await conversation.Agent.SerializeSessionAsync(conversation.Session, cancellationToken: ct);
            var payload = JsonSerializer.Serialize(new SessionEnvelope(conversation.Model.ModelKey, state),
                SessionJson);
            await cache.SetAsync(conversation.SessionKey, payload,
                TimeSpan.FromMinutes(Math.Max(1, options.CurrentValue.SessionTtlMinutes)), ct);
        }
        catch (Exception ex)
        {
            Log.LogSessionSnapshotFailed(_logger, ex, conversation.SessionId, conversation.Model.ModelKey);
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
            }
        }, loggerFactory);

        return (agent, null);
    }

    /// <summary>
    /// 会话恢复：快照存在且模型一致才复用；缺失/损坏/模型不同/旧格式一律新建（不阻塞对话）。
    /// </summary>
    private async ValueTask<AgentSession> LoadSessionAsync(AIAgent agent, string sessionKey, string modelKey,
        CancellationToken ct)
    {
        var cached = await cache.GetAsync<string>(sessionKey, ct);
        if (string.IsNullOrWhiteSpace(cached))
        {
            return await agent.CreateSessionAsync(ct);
        }

        try
        {
            using var document = JsonDocument.Parse(cached);
            var envelope = document.RootElement.Deserialize<SessionEnvelope>(SessionJson);
            if (envelope is null
                || !string.Equals(envelope.ModelKey, modelKey, StringComparison.Ordinal))
            {
                // 切换模型即重置上下文：语义可解释，且避免跨模型复用历史导致上下文超限/工具调用失败
                return await agent.CreateSessionAsync(ct);
            }

            return await agent.DeserializeSessionAsync(envelope.State, cancellationToken: ct);
        }
        catch (JsonException)
        {
            return await agent.CreateSessionAsync(ct);
        }
    }

    /// <summary>入站消息归一：过滤空内容、保留最近 N 条（模型级上限只能更小）</summary>
    private static List<ChatMessage> BuildMessages(AiOptions settings, AiModelDescriptor model,
        IReadOnlyList<AiChatMessage> messages)
    {
        var globalMax = Math.Max(2, settings.MaxMessages);
        var max = model.MaxContextMessages > 0
            ? Math.Min(globalMax, Math.Max(2, model.MaxContextMessages))
            : globalMax;

        var history = messages.Where(message => !string.IsNullOrWhiteSpace(message.Content)).ToList();
        if (history.Count > max)
        {
            history = history.Skip(history.Count - max).ToList();
        }

        return history.Select(message => new ChatMessage(ToRole(message.Role), message.Content)).ToList();
    }

    private static ChatRole ToRole(string? role)
        => role?.Trim().ToLowerInvariant() switch
        {
            "system" => ChatRole.System,
            "assistant" => ChatRole.Assistant,
            _ => ChatRole.User
        };


    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 模型 {ModelKey} 调用失败，单层降级到 {FallbackKey}")]
        public static partial void LogModelCallFailed(ILogger logger, Exception exception, string? modelKey, string? fallbackKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 模型 {ModelKey} 流式首帧前失败，单层降级到 {FallbackKey}")]
        public static partial void LogStreamFirstFrameFailed(ILogger logger, Exception exception, string? modelKey, string? fallbackKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "AI 模型 {ModelKey} 配置的降级模型 {FallbackKey} 不可用（已停用或删除），本次不降级")]
        public static partial void LogFallbackUnavailable(ILogger logger, string? modelKey, string? fallbackKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "写入 AI 用量记录失败（sessionId={SessionId}, modelKey={ModelKey}）")]
        public static partial void LogUsageRecordFailed(ILogger logger, Exception exception, string? sessionId, string? modelKey);

        [LoggerMessage(Level = LogLevel.Warning, Message = "保存 AI 会话快照失败（sessionId={SessionId}, modelKey={ModelKey}）：下一轮将新建上下文")]
        public static partial void LogSessionSnapshotFailed(ILogger logger, Exception exception, string? sessionId, string? modelKey);
    }
}
