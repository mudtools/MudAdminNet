using System.Runtime.CompilerServices;
using System.Text.Json;

using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Ai;
using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Context;

namespace RuoYi.Infrastructure.Ai;

/// <summary>
/// 基于 Microsoft Agent Framework 的聊天实现（docs §5.8）：
/// 每次对话用 <see cref="ChatClientAgent"/> 承载「指令 + AIFunction 工具 + 模型调用」，
/// 会话状态经 <see cref="AIAgent.SerializeSessionAsync"/> 序列化后存 Redis（按 SessionId 续接，TTL 可配），
/// 因此多实例部署下同一会话也能在任意节点恢复。
/// 同时实现非流式（RunAsync）与流式（RunStreamingAsync）两条通道，共享同一会话快照。
/// </summary>
public sealed class MafAiChatClient(
    IAiChatClientProvider clientProvider,
    IEnumerable<AIFunction> functions,
    IMcpClientToolSource mcpToolSource,
    ICacheStore cache,
    ICurrentUser currentUser,
    IOptionsMonitor<AiOptions> options,
    ILoggerFactory loggerFactory) : IAiChatClient, IAiChatStreamClient
{

    public async Task<AiChatReply> ChatAsync(AiChatRequest request, CancellationToken ct = default)
    {
        var settings = ValidateSettings();
        var conversation = await PrepareAsync(request, ct);
        var response = await conversation.Agent.RunAsync(conversation.Messages, conversation.Session,
            cancellationToken: ct);

        await SaveSessionAsync(conversation, settings, ct);

        // 多智能体模式会产出「规划 + 回答」两条助手消息，正文只取最后一条（最终回答）
        var text = response.Messages.LastOrDefault(message => message.Role == ChatRole.Assistant)?.Text
                   ?? response.Text;
        return new AiChatReply(conversation.SessionId, text, settings.Model);
    }

    public async IAsyncEnumerable<AiChatStreamChunk> ChatStreamAsync(AiChatRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var settings = ValidateSettings();
        var conversation = await PrepareAsync(request, ct);

        // MAF 的增量以 AgentResponseUpdate.Text 暴露；空增量（工具调用帧）不下发。
        // 多智能体模式：优先只下发最终回答 Agent 的增量；若无法识别 AgentId 则退化为全量下发。
        var pending = new List<AiChatStreamChunk>();
        var matchedAnswerAgent = false;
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

        await SaveSessionAsync(conversation, settings, ct);
        yield return new AiChatStreamChunk(conversation.SessionId, string.Empty, true);
    }

    /// <summary>
    /// 一次对话的运行时上下文（Agent + 会话 + 待发送消息 + 会话 id/缓存键）：
    /// <see cref="SessionKey"/> 按用户分区（ai:session:{userId}:{sessionId}），
    /// <see cref="AnswerAgentId"/> 仅多智能体模式有值，用于流式过滤「规划 Agent」的增量。
    /// </summary>
    private sealed record MafConversation(string SessionId, string SessionKey, AIAgent Agent, AgentSession Session,
        List<ChatMessage> Messages, string? AnswerAgentId);

    private AiOptions ValidateSettings()
    {
        var settings = options.CurrentValue;
        if (!settings.Enabled)
        {
            throw new ServiceException("AI 能力未启用：请配置 Ai:Enabled=true 并注入模型密钥");
        }
        return settings;
    }

    /// <summary>准备 Agent 与会话（缓存命中则反序列化，缺失/损坏时新建）</summary>
    private async Task<MafConversation> PrepareAsync(AiChatRequest request, CancellationToken ct)
    {
        if (request.Messages is not { Count: > 0 })
        {
            throw new DomainException("对话消息不能为空");
        }

        var settings = options.CurrentValue;

        // 本地工具（AIFunction）+ 外部 MCP 工具（McpClientTool 即 AIFunction），失败时后者为空
        var remoteTools = await mcpToolSource.GetToolsAsync(ct);
        var allTools = functions.Concat(remoteTools).Cast<AITool>().ToList();
        var (tools, instructions) = SelectProfile(settings, request.Messages, allTools);

        var (agent, answerAgentId) = CreateAgent(settings, tools, instructions);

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
        var session = await LoadSessionAsync(agent, sessionKey, ct);
        return new MafConversation(sessionId, sessionKey, agent, session, BuildMessages(settings, request.Messages),
            answerAgentId);
    }

    private async Task SaveSessionAsync(MafConversation conversation, AiOptions settings, CancellationToken ct)
    {
        var state = await conversation.Agent.SerializeSessionAsync(conversation.Session, cancellationToken: ct);
        await cache.SetAsync(conversation.SessionKey, state.GetRawText(),
            TimeSpan.FromMinutes(Math.Max(1, settings.SessionTtlMinutes)), ct);
    }

    /// <summary>
    /// 选择本次请求的「专家配置」：
    /// <list type="bullet">
    /// <item>多智能体模式：走工作流的规划 + 回答，工具全量、指令由工作流决定；</item>
    /// <item>专家路由开启：按关键词选运维（全量工具）/ 通用（不挂工具，省 token）；</item>
    /// <item>默认：单 Agent + 全局指令 + 全量工具。</item>
    /// </list>
    /// </summary>
    private static (List<AITool> Tools, string? Instructions) SelectProfile(AiOptions settings,
        IReadOnlyList<AiChatMessage> messages, List<AITool> allTools)
    {
        if (settings.UseMultiAgent || !settings.UseSpecialistRouting)
        {
            return (allTools, string.IsNullOrWhiteSpace(settings.SystemPrompt) ? null : settings.SystemPrompt);
        }

        var lastUserText = messages.LastOrDefault(message => !string.IsNullOrWhiteSpace(message.Content))?.Content;
        var intent = SpecialistRouter.Route(lastUserText, settings);
        return intent == SpecialistRouter.Ops
            ? (allTools, settings.OpsPrompt)
            : ([], settings.GeneralPrompt);
    }

    /// <summary>
    /// 构建 Agent：默认单 Agent（省一次模型调用）；<see cref="AiOptions.UseMultiAgent"/> 开启时
    /// 用 MAF Workflows 的顺序编排（规划 → 回答），两者共享同一 IChatClient 与工具集。
    /// </summary>
    private (AIAgent Agent, string? AnswerAgentId) CreateAgent(AiOptions settings, List<AITool> tools,
        string? instructions)
    {
        var chatClient = clientProvider.GetClient();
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

    /// <summary>会话恢复：缓存命中则反序列化，缺失/损坏时新建（损坏不阻塞对话）</summary>
    private async ValueTask<AgentSession> LoadSessionAsync(AIAgent agent, string sessionKey, CancellationToken ct)
    {
        var cached = await cache.GetAsync<string>(sessionKey, ct);
        if (string.IsNullOrWhiteSpace(cached))
        {
            return await agent.CreateSessionAsync(ct);
        }

        try
        {
            using var document = JsonDocument.Parse(cached);
            return await agent.DeserializeSessionAsync(document.RootElement, cancellationToken: ct);
        }
        catch (JsonException)
        {
            return await agent.CreateSessionAsync(ct);
        }
    }

    /// <summary>入站消息归一：过滤空内容、保留最近 N 条（MaxMessages）</summary>
    private static List<ChatMessage> BuildMessages(AiOptions settings, IReadOnlyList<AiChatMessage> messages)
    {
        var max = Math.Max(2, settings.MaxMessages);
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
