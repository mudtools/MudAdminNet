using System.Runtime.CompilerServices;
using System.Text.Json;

using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Ai;
using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Context;
using RuoYi.Application.Ai.Ports;

namespace RuoYi.Infrastructure.Ai;

/// <summary>
/// 基于 Microsoft Agent Framework 的聊天实现（docs §5.8 / ai-config-remediation-plan §8）：
/// 每轮按 <c>modelKey</c> 从 <see cref="IAiModelRegistry"/> 解析模型，用 <see cref="ChatClientAgent"/> 承载
/// 「指令 + AIFunction 工具 + 模型调用」，会话状态经 <see cref="AIAgent.SerializeSessionAsync"/> 序列化后存 Redis。
/// <para>
/// 会话快照带模型绑定（<c>{ modelKey, state }</c>）：模型与本次解析结果不一致即新建会话，避免跨模型串味。
/// 快照写入放在 <c>finally</c> 且使用未取消的令牌——客户端 abort（B12）也要保住已生成的部分。
/// </para>
/// </summary>
public sealed class MafAiChatClient(
    IAiModelRegistry modelRegistry,
    IAiChatClientProvider clientProvider,
    IEnumerable<AIFunction> functions,
    IMcpClientToolSource mcpToolSource,
    ICacheStore cache,
    ICurrentUser currentUser,
    IOptionsMonitor<AiOptions> options,
    ILoggerFactory loggerFactory) : IAiChatClient, IAiChatStreamClient
{
    private static readonly JsonSerializerOptions SessionJson = new(JsonSerializerDefaults.Web);

    private readonly ILogger _logger = loggerFactory.CreateLogger<MafAiChatClient>();

    public async Task<AiChatReply> ChatAsync(AiChatRequest request, CancellationToken ct = default)
    {
        var conversation = await PrepareAsync(request, ct);
        try
        {
            var response = await conversation.Agent.RunAsync(conversation.Messages, conversation.Session,
                cancellationToken: ct);

            // 多智能体模式会产出「规划 + 回答」两条助手消息，正文只取最后一条（最终回答）
            var text = response.Messages.LastOrDefault(message => message.Role == ChatRole.Assistant)?.Text
                       ?? response.Text;
            return new AiChatReply(conversation.SessionId, text, conversation.Model.ModelName);
        }
        finally
        {
            await SaveSessionAsync(conversation, CancellationToken.None);
        }
    }

    public async IAsyncEnumerable<AiChatStreamChunk> ChatStreamAsync(AiChatRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var conversation = await PrepareAsync(request, ct);

        // MAF 的增量以 AgentResponseUpdate.Text 暴露；空增量（工具调用帧）不下发。
        // 多智能体模式：优先只下发最终回答 Agent 的增量；若无法识别 AgentId 则退化为全量下发。
        var pending = new List<AiChatStreamChunk>();
        var matchedAnswerAgent = false;

        try
        {
            await foreach (var update in conversation.Agent.RunStreamingAsync(conversation.Messages,
                               conversation.Session, cancellationToken: ct))
            {
                if (string.IsNullOrEmpty(update.Text))
                {
                    continue;
                }

                var chunk = new AiChatStreamChunk(conversation.SessionId, update.Text, false);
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

            if (!matchedAnswerAgent)
            {
                foreach (var chunk in pending)
                {
                    yield return chunk;
                }
            }
        }
        finally
        {
            // 客户端 abort（ct 已取消）时同样保存：用 None，否则缓存的 SetAsync 会立刻失败
            await SaveSessionAsync(conversation, CancellationToken.None);
        }

        yield return new AiChatStreamChunk(conversation.SessionId, string.Empty, true);
    }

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

    /// <summary>准备模型、Agent 与会话（模型解析失败直接抛业务异常，不静默回落）</summary>
    private async Task<MafConversation> PrepareAsync(AiChatRequest request, CancellationToken ct)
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

        var model = await modelRegistry.ResolveAsync(request.ModelKey, ct);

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
            _logger.LogWarning(ex, "保存 AI 会话快照失败（sessionId={SessionId}, modelKey={ModelKey}）：下一轮将新建上下文",
                conversation.SessionId, conversation.Model.ModelKey);
        }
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
            Name = "ruoyi-assistant",
            Description = "若依系统智能助手",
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
}
