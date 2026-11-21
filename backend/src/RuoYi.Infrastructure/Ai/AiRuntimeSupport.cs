using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Ai;
using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Context;
using RuoYi.SharedKernel.Options;

namespace RuoYi.Infrastructure.Ai;

/// <summary>
/// AI 运行时信息（docs v2.0 §5.3.3）：模型、上下文窗口、会话 TTL、多智能体开关与工具名。
/// 工具集合 = 本地 AIFunction + 外部 MCP 工具（MCP 不可达时由 <see cref="McpClientToolSource"/> 降级为空）。
/// </summary>
public sealed class AiRuntimeInfoProvider(
    IOptionsMonitor<AiOptions> options,
    IEnumerable<AIFunction> functions,
    IMcpClientToolSource mcpToolSource) : IAiRuntimeInfoProvider
{
    public async Task<AiRuntimeInfo> GetAsync(CancellationToken ct = default)
    {
        var settings = options.CurrentValue;

        var tools = functions.Select(function => function.Name).ToList();
        foreach (var tool in await mcpToolSource.GetToolsAsync(ct))
        {
            if (!tools.Contains(tool.Name, StringComparer.OrdinalIgnoreCase))
            {
                tools.Add(tool.Name);
            }
        }

        return new AiRuntimeInfo(settings.Enabled, settings.Model, settings.MaxMessages,
            settings.SessionTtlMinutes, settings.UseMultiAgent, tools);
    }
}

/// <summary>
/// AI 会话存储（Redis）：只允许删除当前登录用户命名空间内的会话。
/// 键格式由 <see cref="AiSessionKeys"/> 统一，写入侧见 <see cref="MafAiChatClient"/>。
/// </summary>
public sealed class AiSessionStore(ICacheStore cache, ICurrentUser currentUser) : IAiSessionStore
{
    /// <summary>会话标识最大长度（防止构造超长键）</summary>
    private const int MaxSessionIdLength = 64;

    public Task<bool> DeleteAsync(string sessionId, CancellationToken ct = default)
    {
        var userId = currentUser.UserId;
        if (userId is null || !IsValidSessionId(sessionId))
        {
            return Task.FromResult(false);
        }

        return cache.RemoveAsync(AiSessionKeys.Key(userId.Value, sessionId.Trim()), ct);
    }

    private static bool IsValidSessionId(string? sessionId)
        => !string.IsNullOrWhiteSpace(sessionId)
           && sessionId.Length <= MaxSessionIdLength
           && !sessionId.Contains(':', StringComparison.Ordinal);
}
