namespace MudAdmin.Api.Contracts.Ai;

/// <summary>可选模型（对话页下拉；只暴露展示所需字段，不含端点与密钥）</summary>
public sealed record AiModelOption(
    string ModelKey,
    string DisplayName,
    string? Provider,
    bool SupportsTools,
    bool IsDefault,
    bool SupportsVision = false);

/// <summary>已发布智能体选项；会话按 AgentId 与发布版本隔离。
/// AllowModelOverride = 发布快照治理配置是否允许对话页切换模型（快照缺失视为允许）。</summary>
public sealed record AiAgentOption(
    long AgentId,
    string AgentKey,
    string Name,
    string? Description,
    int VersionNo,
    string ModelKey,
    AiAgentBasicConfig Basic,
    bool IsBuiltIn = false,
    bool AllowModelOverride = true,
    /// <summary>图标（Iconify 名称，如 lucide:bot）；留空时前端回退统一机器人图标</summary>
    string? Icon = null,
    /// <summary>绑定的知识库数量（来自归一关系表，发布快照不保存知识 ID）</summary>
    int KnowledgeCount = 0,
    /// <summary>快照内的本地工具数量（skills.toolNames）</summary>
    int ToolCount = 0,
    /// <summary>绑定的 MCP 服务数量（来自归一关系表）</summary>
    int McpServerCount = 0,
    /// <summary>存在与已发布快照语义不一致的草稿（仅管理端提示用，不参与对话）</summary>
    bool HasUnpublishedDraft = false);

/// <summary>AI 能力与运行时信息（前端据此决定展示对话区、智能体选择还是引导态）：Enabled = 总开关 Ai:Enabled 且至少一个启用模型
/// （已发布智能体是可选增强，缺失不影响对话）；Tools = 可用工具名（本地 AIFunction + 外部 MCP）；Models = 启用模型清单；
/// UserDefaultModelKey = 当前用户上次选择的模型（悬空/已停用时为 null，前端回落系统默认）。</summary>
public sealed record AiRuntimeInfo(
    bool Enabled,
    string? DefaultModelKey,
    int MaxMessages,
    int SessionTtlMinutes,
    IReadOnlyList<string> Tools,
    IReadOnlyList<AiModelOption> Models,
    string? UserDefaultModelKey = null,
    bool AttachmentEnabled = false,
    int AttachmentMaxFiles = 0,
    bool AttachmentRequireConsent = false,
    bool AttachmentConsented = false,
    IReadOnlyList<AiAgentOption>? Agents = null,
    long? DefaultAgentId = null,
    bool MemoryEnabled = false,
    bool ReasoningEnabled = false,
    bool RecommendationEnabled = false,
    bool RemoteFileEnabled = false);

/// <summary>保存用户默认模型（POST /ai/preference；模型必须存在且启用）</summary>
public sealed record AiPreferenceRequest(string? ModelKey);

/// <summary>连通性测试结果（仅管理端可见；<paramref name="Message"/> 为上游错误摘要，已截断）</summary>
public sealed record AiModelTestResult(bool Success, long LatencyMs, string? Message);

/// <summary>连通性测试请求（管理端 POST /ai/model/test，保存前后共用）：
/// BaseUrl 与 ModelName 均非空 = 草稿路径（不落库、不记用量、不进客户端缓存）；否则必须带 Id = 测试已落库模型。
/// ModelType 缺省按 Chat，草稿 Embedding 必须带正整数 Dimension；已落库模型的类型以库中记录为准。</summary>
/// <param name="ApiKey">必须是顶层属性：操作日志按顶层属性名排除（OperLogMiddleware.ExcludeParams）。</param>
public sealed record AiModelTestRequest(
    long? Id,
    string? BaseUrl,
    string? ModelName,
    string? ApiKey,
    int? TimeoutSeconds,
    string? ModelType = null,
    int? Dimension = null);

/// <summary>模型连通性测试端口（管理端 POST /ai/model/test）：按用途分派最小调用（Chat 走对话链路、Embedding 走向量接口、
/// Rerank 走 /rerank），同一端点/密钥/超时口径，返回耗时与错误摘要。</summary>
public interface IAiModelProbe
{
    /// <summary>按类型做一次最小调用，返回耗时与错误摘要（保存前草稿与已存模型共用）</summary>
    Task<AiModelTestResult> TestAsync(AiModelTestRequest request, CancellationToken ct = default);
}

/// <summary>AI 运行时信息端口（实现聚合 AiOptions + 已注册工具，避免控制器依赖 M.E.AI 类型）</summary>
public interface IAiRuntimeInfoProvider
{
    /// <summary>读取运行时信息（MCP 工具探测失败时退化为仅本地工具）</summary>
    Task<AiRuntimeInfo> GetAsync(CancellationToken ct = default);
}
