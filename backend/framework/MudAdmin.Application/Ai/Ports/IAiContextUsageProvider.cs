using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 上下文用量提供器（GET /ai/session/{sessionId}/context-usage）：
/// 按与裁剪相同的轮数/字符预算口径估算已用 token 与是否已压缩；会话不存在返回 null。
/// </summary>
public interface IAiContextUsageProvider
{
    /// <summary>读取指定会话的上下文用量（仅当前用户可见）</summary>
    Task<AiContextUsage?> GetAsync(string sessionId, CancellationToken ct = default);
}

/// <summary>
/// 未装配 AI 适配器时的空实现（如 JobWorker、模块 DI 冒烟）：
/// 不对外暴露上下文用量接口的宿主无需该能力，返回 null 即可。
/// </summary>
public sealed class NullAiContextUsageProvider : IAiContextUsageProvider
{
    public Task<AiContextUsage?> GetAsync(string sessionId, CancellationToken ct = default)
        => Task.FromResult<AiContextUsage?>(null);
}
