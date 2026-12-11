using System.Text.Json;
using System.Text.Json.Serialization;

using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// SSE <c>error</c> 帧的业务错误码（docs/需求说明-05-AI.md）：
/// 前端只按该码分流，禁止解析文案。新增取值必须同步前端分流表与契约用例。
/// </summary>
public static class AiChatErrorCodes
{
    /// <summary>请求过于频繁（限流）</summary>
    public const string RateLimited = "rate_limited";

    /// <summary>模型每日配额用尽</summary>
    public const string QuotaExceeded = "quota_exceeded";

    /// <summary>模型不可用（未启用/已删除/配置错误）；智能体问题用 <see cref="AgentUnavailable"/>，不再复用本码</summary>
    public const string ModelUnavailable = "model_unavailable";

    /// <summary>智能体不可用（不存在/未发布/受众不含当前端）；与模型问题分流，前端文案分别指向治理对象</summary>
    public const string AgentUnavailable = "agent_unavailable";

    /// <summary>智能体已锁定模型，用户指定了其他模型（见发布快照 Governance.AllowModelOverride）</summary>
    public const string ModelLocked = "model_locked";

    /// <summary>需要先确认上传内容使用条款</summary>
    public const string ConsentRequired = "consent_required";

    /// <summary>上游调用失败或其他未分类错误</summary>
    public const string UpstreamError = "upstream_error";

    /// <summary>知识检索或向量服务不可用（不等同于零命中）</summary>
    public const string RetrievalUnavailable = "retrieval_unavailable";

    /// <summary>作用域冲突：<c>agentId</c> 与 <c>knowledgeBaseId</c> 不能同时提供</summary>
    public const string ScopeConflict = "scope_conflict";

    /// <summary>知识库作用域不可用（不存在或当前用户无读取权限；与「没有命中」区分）</summary>
    public const string ScopeUnavailable = "scope_unavailable";

    /// <summary>子智能体引用存在循环（解析期 DFS 环检测阻断）</summary>
    public const string AgentCycleDetected = "agent_cycle_detected";

    /// <summary>子智能体调用深度超过上限</summary>
    public const string AgentDepthExceeded = "agent_depth_exceeded";

    /// <summary>子智能体不可用（未发布/已归档/不可见），运行期无法调用</summary>
    public const string SubAgentUnavailable = "subagent_unavailable";

    /// <summary>技能包不可用（不存在/已删除/已停用），运行期无法注入技能正文</summary>
    public const string SkillUnavailable = "skill_unavailable";

    /// <summary>技能包校验失败（大小/条目/扩展名/路径穿越/SKILL.md 缺失等）</summary>
    public const string SkillInvalidPackage = "skill_invalid_package";

    /// <summary>技能包停用或无权使用</summary>
    public const string SkillForbidden = "skill_forbidden";
}

/// <summary>
/// 带业务错误码的 AI 异常：SSE 路径据此输出 <c>{ code, message }</c>，
/// 避免控制器用文案关键字猜测错误类别。
/// </summary>
public sealed class AiChatException(string errorCode, string message) : ServiceException(message)
{
    /// <summary>业务错误码（取值见 <see cref="AiChatErrorCodes"/>）；有意遮蔽基类字符串错误码，SSE 帧按本属性分流</summary>
    public new string ErrorCode { get; } = errorCode;
}

/// <summary>聊天消息（role 仅 user/assistant；system 由服务端注入）</summary>
/// <param name="Role">角色：user / assistant</param>
/// <param name="Content">正文（有附件时可为空）</param>
/// <param name="Attachments">本轮附件（只带 ossId 与元数据，字节由服务端按归属读取）</param>
public sealed record AiChatMessage(
    string Role,
    string Content,
    IReadOnlyList<AiChatAttachment>? Attachments = null);

/// <summary>
/// 附件类型：沿用 role 的"稳定小写码"风格（不是枚举），前端无需做数字/字符串转换，
/// 新增类型必须同步前后端白名单与契约用例。
/// </summary>
public static class AiAttachmentKind
{
    /// <summary>文本文档（txt/md/csv/json/log/docx/xlsx/pdf，服务端抽取为文本）</summary>
    public const string Text = "text";

    /// <summary>图片（仅支持视觉的模型可用，按 DataContent 直接送入模型）</summary>
    public const string Image = "image";
}

/// <summary>
/// 附件引用（docs/需求说明-05-AI.md）：
/// 客户端只传 <paramref name="OssId"/> 与展示元数据；服务端校验上传者归属后再读取内容，
/// 防止通过伪造 ossId 读取他人文件。
/// </summary>
public sealed record AiChatAttachment(
    string Kind,
    // 雪花 ID 超过 JS 安全整数：前端从上传接口拿到的是字符串，允许按字符串读入避免精度丢失
    [property: JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)] long OssId,
    string? Name = null,
    string? MimeType = null)
{
    /// <summary>是否图片附件</summary>
    [JsonIgnore]
    public bool IsImage => string.Equals(Kind, AiAttachmentKind.Image, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// 附件元数据 JSON（<c>sys_ai_chat_turn.attachments_json</c>）：写入与读取共用同一序列化口径，
/// 只存 kind/ossId/name/mimeType，<b>绝不</b>存字节。
/// </summary>
public static class AiAttachmentJson
{
    /// <summary>序列化附件元数据（空集合返回 null，落库即空）</summary>
    public static string? Serialize(IReadOnlyList<AiChatAttachment>? attachments)
        => attachments is { Count: > 0 } ? JsonSerializer.Serialize(attachments, JsonDefaults.Web) : null;

    /// <summary>反序列化附件元数据（空/损坏一律返回空集合，历史回显不因脏数据报错）</summary>
    public static IReadOnlyList<AiChatAttachment> Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<AiChatAttachment>>(json, JsonDefaults.Web) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

/// <summary>
/// 本轮临时采样参数覆盖（PRD-23 §3.3）：仅本轮生效、不落库、不影响会话绑定模型；
/// 缺省（null）表示使用智能体发布快照值。校验范围复用 <c>AiAgentConfigCodec.NormalizeParameters</c>。
/// </summary>
public sealed record AiSamplingOverride(
    double? Temperature = null,
    double? TopP = null,
    int? MaxOutputTokens = null,
    string? ReasoningEffort = null);

/// <summary>
/// 聊天请求（/ai/chat 与 /ai/chat/stream 共用）：
/// <paramref name="SessionId"/> 为空表示新会话，由服务端生成并回传；
/// <paramref name="ModelKey"/> 为空表示使用 Agent 发布快照中的模型。
/// <paramref name="AgentId"/> 为空表示使用内置系统助手；会话按 Agent 与发布版本隔离。
/// <paramref name="KnowledgeBaseId"/> 非空表示「知识库作用域会话」：检索范围恒为该单库，
/// 与 <paramref name="AgentId"/> 互斥（同时提供按作用域冲突拒绝）。
/// </param>
/// <param name="PreviewAgentVersionId">
/// 草稿预览通道（仅 <c>/ai/agent/preview-chat/stream</c> 使用）：非 null 即进入预览模式——
/// 智能体取该<b>草稿版本</b>快照（&gt;0），整轮不写会话/用量、不占配额、忽略客户端 sessionId
/// （每轮新上下文）、跳过长期记忆召回与上下文代际重置；子智能体调用由父链路传 0（非 null）
/// 继承预览语义，仍按已发布快照执行。正常对话恒为 null。
/// </param>
/// </summary>
public sealed record AiChatRequest(
string? SessionId,
IReadOnlyList<AiChatMessage> Messages,
string? ModelKey = null,
long? AgentId = null,
long? KnowledgeBaseId = null,
/// <summary>本轮临时采样参数覆盖（调试用途，仅本轮生效）</summary>
AiSamplingOverride? Override = null,
long? PreviewAgentVersionId = null);

/// <summary>回答引用的知识片段；历史重放时仍需按当前用户权限过滤</summary>
/// <para>
/// 位置四元组（PRD F5.1/F5.2）：供前端引用锚点定位原文区间与页码跳转；
/// 落库格式由 <see cref="AiCitationJson"/> 承载，新增字段带默认值，旧数据可反序列化。
/// </para>
public sealed record AiChatCitation(
[property: JsonPropertyName("knowledgeId")] long KnowledgeId,
[property: JsonPropertyName("knowledgeName")] string KnowledgeName,
[property: JsonPropertyName("documentId")] long DocumentId,
[property: JsonPropertyName("fileName")] string FileName,
[property: JsonPropertyName("chunkId")] long ChunkId,
[property: JsonPropertyName("chunkNo")] int ChunkNo,
[property: JsonPropertyName("snippet")] string Snippet,
[property: JsonPropertyName("score")] double Score,
[property: JsonPropertyName("documentCode")] string? DocumentCode = null,
[property: JsonPropertyName("startPosition")] int StartPosition = 0,
[property: JsonPropertyName("endPosition")] int EndPosition = 0,
[property: JsonPropertyName("heading")] string? Heading = null,
[property: JsonPropertyName("page")] int? Page = null,
/// <summary>页内纵坐标（pt，左上原点 y 向下）；缺失时为 null，供 PDF 定位查看器画框。</summary>
[property: JsonPropertyName("top")] double? Top = null,
/// <summary>页内横坐标（pt）；缺失时为 null。</summary>
[property: JsonPropertyName("left")] double? Left = null,
/// <summary>命中高亮区间（相对 snippet，后端已合并去重）；无命中时为 null。</summary>
[property: JsonPropertyName("highlightRanges")] IReadOnlyList<AiHighlightRange>? HighlightRanges = null);

/// <summary>引用元数据 JSON：只存展示与重新鉴权所需标识，不存文档正文</summary>
public static class AiCitationJson
{
    public static string? Serialize(IReadOnlyList<AiChatCitation>? citations)
        => citations is { Count: > 0 } ? JsonSerializer.Serialize(citations, JsonDefaults.Web) : null;

    public static IReadOnlyList<AiChatCitation> Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<AiChatCitation>>(json, JsonDefaults.Web) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

/// <summary>
/// 聊天响应（会话 id + 助手回复 + 实际使用的上游模型名）。
/// <para>
/// 降级可见性：<paramref name="ModelKey"/> 为实际服务的模型标识，
/// <paramref name="DegradedFrom"/> 非空表示"主模型在首字节前失败、已按有序链降级"（如 m1→m2→m3），
/// 前端据此提示"已降级至 X"，绝不静默换模型。
/// </para>
/// </summary>
public sealed record AiChatReply(
    string SessionId,
    string Content,
    string Model,
    string? ModelKey = null,
    /// <summary>实际降级链路（如 m1→m2→m3）；未降级为 null</summary>
    string? DegradedFrom = null,
    IReadOnlyList<AiChatCitation>? Citations = null,
    string? ReasoningContent = null,
    IReadOnlyList<string>? RecommendedQuestions = null,
    /// <summary>本轮生效的采样参数快照（含临时覆盖后的最终值，便于调试与回溯）</summary>
    AiAgentModelParameters? EffectiveParameters = null);

/// <summary>可选模型（对话页下拉；只暴露展示所需字段，不含端点与密钥）</summary>
public sealed record AiModelOption(
    string ModelKey,
    string DisplayName,
    string? Provider,
    bool SupportsTools,
    bool IsDefault,
    bool SupportsVision = false);

/// <summary>
/// 已发布智能体选项；会话按 AgentId 与发布版本隔离。
/// <paramref name="AllowModelOverride"/> = 发布快照治理配置是否允许用户在对话页切换模型（快照缺失视为允许）。
/// </summary>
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

/// <summary>
/// AI 能力与运行时信息（前端据此决定展示对话区、智能体选择还是引导态）：
/// <paramref name="Enabled"/> = 总开关 <c>Ai:Enabled</c> 且至少存在一个启用模型（已发布智能体是可选增强，
/// 缺失时不影响对话）；<paramref name="Tools"/> 为可用工具名（本地 AIFunction + 外部 MCP）；
/// <paramref name="Models"/> 为启用模型清单；
/// <paramref name="UserDefaultModelKey"/> 为当前用户上次选择的模型（悬空/已停用时为 null，前端回落系统默认）。
/// </summary>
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

/// <summary>单个模型的用量聚合（运营看板一行）</summary>
public sealed record AiUsageItem(
    string ModelKey,
    string? ModelName,
    int Calls,
    int Failures,
    int InputTokens,
    int OutputTokens,
    int AvgDurationMs);

/// <summary>
/// 用量总览（GET /ai/usage/overview）：
/// <paramref name="Days"/> 为统计窗口（含今天），成功率按调用次数计，降级次数单列。
/// </summary>
public sealed record AiUsageOverview(
    int Days,
    int TotalCalls,
    int Failures,
    double SuccessRate,
    int DegradedCalls,
    int InputTokens,
    int OutputTokens,
    int AvgDurationMs,
    IReadOnlyList<AiUsageItem> Items);

/// <summary>连通性测试结果（仅管理端可见；<paramref name="Message"/> 为上游错误摘要，已截断）</summary>
public sealed record AiModelTestResult(bool Success, long LatencyMs, string? Message);

/// <summary>
/// 连通性测试请求（管理端 <c>POST /ai/model/test</c>，保存前后共用）：
/// <para>
/// <c>BaseUrl</c> 与 <c>ModelName</c> 均非空 → <b>草稿路径</b>（不落库、不记用量、不进客户端缓存）；
/// 否则必须带 <c>Id</c> → 测试已落库模型。
/// </para>
/// <para>
/// <c>ModelType</c> 缺省按 Chat；草稿 Embedding 必须带正整数 <c>Dimension</c>；
/// 已落库模型的类型以库中记录为准（请求值只对草稿生效）。
/// </para>
/// <para>
/// <c>ApiKey</c> 必须是顶层属性：操作日志按顶层属性名排除（<c>OperLogMiddleware.ExcludeParams</c>）。
/// </para>
/// </summary>
public sealed record AiModelTestRequest(
    long? Id,
    string? BaseUrl,
    string? ModelName,
    string? ApiKey,
    int? TimeoutSeconds,
    string? ModelType = null,
    int? Dimension = null);

/// <summary>
/// 模型连通性测试端口（管理端 POST /ai/model/test）：
/// 按模型用途分派最小调用（Chat 走对话链路、Embedding 走向量接口、Rerank 走 /rerank），
/// 同一端点/密钥/超时口径，返回耗时与错误摘要。
/// </summary>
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

/// <summary>AI 会话键约定（写入方与删除方共用同一合法性口径）</summary>
public static class AiSessionKeys
{
    /// <summary>会话标识最大长度（防止构造超长键拖垮缓存）</summary>
    public const int MaxSessionIdLength = 64;

    /// <summary>
    /// 会话标识是否合法：非空、限长、不含 ':'（分隔符会破坏用户分区，
    /// 例如传入 "1:x" 会被拼成别人的键）。写入与删除两侧必须同口径校验。
    /// </summary>
    public static bool IsValid(string? sessionId)
        => !string.IsNullOrWhiteSpace(sessionId)
           && sessionId.Length <= MaxSessionIdLength
           && !sessionId.Contains(':', StringComparison.Ordinal);
}

/// <summary>
/// 聊天客户端端口（对外契约；实现见 Infrastructure/Ai，基于 Microsoft Agent Framework 的 ChatClientAgent）。
/// 替换 Agent 实现（AIAgent/工作流/多智能体）不影响控制器与前端契约。
/// </summary>
public interface IAiChatClient
{
    /// <summary>发送一次对话（非流式）</summary>
    Task<AiChatReply> ChatAsync(AiChatRequest request, CancellationToken ct = default);
}

/// <summary>
/// 待确认的 AI 工具动作（M4 提议 + 确认）：
/// 仅下发给前端渲染确认卡片，真正的写入由用户点击后调用确认端点完成。
/// </summary>
public sealed record AiPendingAction(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("format")] string Format,
    [property: JsonPropertyName("summary")] string Summary);

/// <summary>
/// 流式增量（SSE data 负载：sessionId / 增量文本 / 是否结束）。
/// 每个帧都带 <paramref name="ModelKey"/>，首个帧即可让前端显示"当前模型"；
/// <paramref name="DegradedFrom"/> 非空表示本轮流式在首字节前降级（前端提示一次即可）。
/// <paramref name="ScopeKind"/>/<paramref name="ScopeId"/> 标识本轮检索作用域（agent / knowledge），
/// 前端据此在历史会话中恢复作用域。
/// </summary>
public sealed record AiChatStreamChunk(
    [property: JsonPropertyName("sessionId")] string SessionId,
    [property: JsonPropertyName("delta")] string Delta,
    [property: JsonPropertyName("done")] bool Done,
    [property: JsonPropertyName("modelKey")] string? ModelKey = null,
    [property: JsonPropertyName("degradedFrom")] string? DegradedFrom = null,
    [property: JsonPropertyName("phase")] string? Phase = null,
    [property: JsonPropertyName("phaseText")] string? PhaseText = null,
    [property: JsonPropertyName("citations")] IReadOnlyList<AiChatCitation>? Citations = null,
    [property: JsonPropertyName("agentId")] long? AgentId = null,
    [property: JsonPropertyName("agentVersionId")] long? AgentVersionId = null,
    [property: JsonPropertyName("scopeKind")] string? ScopeKind = null,
    [property: JsonPropertyName("scopeId")] long? ScopeId = null,
    [property: JsonPropertyName("reasoningDelta")] string? ReasoningDelta = null,
    [property: JsonPropertyName("recommendations")] IReadOnlyList<string>? Recommendations = null,
    [property: JsonPropertyName("pendingAction")] AiPendingAction? PendingAction = null,
    /// <summary>本轮实际生效的采样参数快照（含临时覆盖后的最终值，调试与回溯用）</summary>
    [property: JsonPropertyName("effectiveParameters")] AiAgentModelParameters? EffectiveParameters = null,
    /// <summary>子智能体调用信息（仅 tool_result 帧携带；供对话时间线展示「已调用子智能体 X（耗时/token）」）</summary>
    [property: JsonPropertyName("subAgent")] AiSubAgentCallInfo? SubAgent = null);

/// <summary>
/// 流式聊天端口（docs/需求说明-01-系统基础设施.md：SSE/AI 流式响应用 IAsyncEnumerable）：
/// 与 <see cref="IAiChatClient"/> 同一 Agent/会话实现，区别在于增量下发。
/// </summary>
public interface IAiChatStreamClient
{
    /// <summary>流式对话（每个增量一个 chunk，最后一个 Done=true 携带会话 id）</summary>
    IAsyncEnumerable<AiChatStreamChunk> ChatStreamAsync(AiChatRequest request, CancellationToken ct = default);
}

/// <summary>
/// 内置工具服务（Agent 的 AIFunction 与 MCP 的 McpServerTool 共用同一实现，避免两套口径）：
/// 只暴露稳定的文本结果，工具协议（AIFunction/MCP）由调用方各自包装。
/// </summary>
public interface IAiToolService
{
    /// <summary>当前登录用户信息（JSON 文本）</summary>
    string GetCurrentUserJson();

    /// <summary>服务端当前时间（JSON 文本）</summary>
    string GetServerTimeJson();
}
