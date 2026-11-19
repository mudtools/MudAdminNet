using System.Text.Json;

using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Ai;
using RuoYi.Api.Contracts.Caching;
using RuoYi.SharedKernel.Options;

namespace RuoYi.Infrastructure.Ai;

/// <summary>
/// 基于 Microsoft Agent Framework 的聊天实现（docs §5.8）：
/// 每次对话用 <see cref="ChatClientAgent"/> 承载「指令 + 工具 + 模型调用」，
/// 会话状态经 <see cref="AIAgent.SerializeSessionAsync"/> 序列化后存 Redis（按 SessionId 续接，TTL 可配），
/// 因此多实例部署下同一会话也能在任意节点恢复。
/// 工具为 Api 注册的 <see cref="AIFunction"/>（与 MCP 工具共用同一服务实现）。
/// </summary>
public sealed class MafAiChatClient(
    IAiChatClientProvider clientProvider,
    IEnumerable<AIFunction> functions,
    ICacheStore cache,
    IOptionsMonitor<AiOptions> options,
    ILoggerFactory loggerFactory) : IAiChatClient
{
    /// <summary>会话快照缓存前缀</summary>
    public const string SessionKeyPrefix = "ai:session:";

    public async Task<AiChatReply> ChatAsync(AiChatRequest request, CancellationToken ct = default)
    {
        var settings = options.CurrentValue;
        if (!settings.Enabled)
        {
            throw new ServiceException("AI 能力未启用：请配置 Ai:Enabled=true 并注入模型密钥");
        }
        if (request.Messages is not { Count: > 0 })
        {
            throw new DomainException("对话消息不能为空");
        }

        var agent = CreateAgent(settings);
        var sessionId = string.IsNullOrWhiteSpace(request.SessionId)
            ? Guid.NewGuid().ToString("N")
            : request.SessionId!.Trim();
        var session = await LoadSessionAsync(agent, sessionId, ct);

        var response = await agent.RunAsync(BuildMessages(settings, request.Messages), session,
            cancellationToken: ct);

        var state = await agent.SerializeSessionAsync(session, cancellationToken: ct);
        await cache.SetAsync(SessionKeyPrefix + sessionId, state.GetRawText(),
            TimeSpan.FromMinutes(Math.Max(1, settings.SessionTtlMinutes)), ct);

        return new AiChatReply(sessionId, response.Text, settings.Model);
    }

    private ChatClientAgent CreateAgent(AiOptions settings)
        => new(clientProvider.GetClient(),
            new ChatClientAgentOptions
            {
                Name = "ruoyi-assistant",
                Description = "若依系统智能助手",
                ChatOptions = new ChatOptions
                {
                    Instructions = string.IsNullOrWhiteSpace(settings.SystemPrompt) ? null : settings.SystemPrompt,
                    Tools = functions.Cast<AITool>().ToList(),
                }
            },
            loggerFactory);

    /// <summary>会话恢复：缓存命中则反序列化，缺失/损坏时新建（损坏不阻塞对话）</summary>
    private async ValueTask<AgentSession> LoadSessionAsync(AIAgent agent, string sessionId, CancellationToken ct)
    {
        var cached = await cache.GetAsync<string>(SessionKeyPrefix + sessionId, ct);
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
