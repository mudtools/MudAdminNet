using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// AI 模型运行时注册表（docs/需求说明-05-AI.md）：
/// 从 sys_ai_model 解析本次对话使用的模型，进程内快照 TTL 60 秒 + 变更广播失效；
/// 库不可用时回落到最后一次成功快照，绝不静默回落到"文件配置"（该兜底已删除）。
/// </summary>
public interface IAiModelRegistry
{
    /// <summary>解析本次对话使用的模型（modelKey 为空取默认；不可用抛业务异常，不静默回落）</summary>
    Task<AiModelDescriptor> ResolveAsync(string? modelKey, CancellationToken ct = default);

    /// <summary>
    /// 按标识查找<b>启用中</b>的模型（找不到返回 null，不抛异常）：
    /// 降级链与"用户偏好校验"需要"查不到也无所谓"的语义，不能复用会抛异常的 <see cref="ResolveAsync"/>。
    /// </summary>
    Task<AiModelDescriptor?> FindAsync(string? modelKey, CancellationToken ct = default);

    /// <summary>当前可选的启用模型（供 /ai/config）</summary>
    Task<IReadOnlyList<AiModelDescriptor>> ListEnabledAsync(CancellationToken ct = default);

    /// <summary>本机快照失效 + 广播其它节点（广播失败仅告警，TTL 兜底）</summary>
    void Invalidate();
}

/// <summary>
/// 单个模型的运行时描述（<see cref="ApiKey"/> 为解密后的明文，只在 Infrastructure 内部流转，禁止进 DTO）。
/// </summary>
public sealed record AiModelDescriptor(
    long Id,
    string ModelKey,
    string DisplayName,
    string? Provider,
    string BaseUrl,
    string ModelName,
    string? ApiKey,
    int TimeoutSeconds,
    int MaxContextMessages,
    string? SystemPrompt,
    bool SupportsTools,
    bool IsDefault,
    IReadOnlyList<string>? FallbackChain = null,
    int DailyCallLimit = 0,
    int DailyTokenLimit = 0,
    bool SupportsVision = false,
    string ModelType = AiModelTypes.Chat,
    double? Temperature = null,
    double? TopP = null,
    int? MaxOutputTokens = null,
    int? Dimension = null,
    string? ReasoningEffort = null,
    string? ReasoningOutput = null,
    int ContextWindowTokens = 0);
