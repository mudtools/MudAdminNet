using System.Text.Json;
using System.Text.Json.Serialization;

using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Api.Contracts.Ai;

/// <summary>SSE error 帧业务错误码：前端只按该码分流、禁止解析文案；新增取值必须同步前端分流表与契约用例。</summary>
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

    /// <summary>技能不可用（不存在/已删除/已停用），运行期无法注入技能正文</summary>
    public const string SkillUnavailable = "skill_unavailable";

    /// <summary>技能校验失败（大小/条目/扩展名/路径穿越/SKILL.md 缺失等）</summary>
    public const string SkillInvalidPackage = "skill_invalid_package";

    /// <summary>技能停用或无权使用</summary>
    public const string SkillForbidden = "skill_forbidden";
}

/// <summary>带业务错误码的 AI 异常：SSE 路径据此输出 { code, message }，避免控制器用文案关键字猜测错误类别。</summary>
public sealed class AiChatException(string errorCode, string message) : ServiceException(message)
{
    /// <summary>业务错误码（取值见 <see cref="AiChatErrorCodes"/>）；有意遮蔽基类字符串错误码，SSE 帧按本属性分流</summary>
    public new string ErrorCode { get; } = errorCode;
}

/// <summary>聊天消息（role 仅 user/assistant，system 由服务端注入）；Content 有附件时可为空，
/// Attachments 只带 ossId 与元数据（字节由服务端按归属读取）。</summary>
public sealed record AiChatMessage(
    string Role,
    string Content,
    IReadOnlyList<AiChatAttachment>? Attachments = null);

/// <summary>附件类型：稳定小写码（非枚举），前端无需数字/字符串转换；新增类型必须同步前后端白名单与契约用例。</summary>
public static class AiAttachmentKind
{
    /// <summary>文本文档（txt/md/csv/json/log/docx/xlsx/pdf，服务端抽取为文本）</summary>
    public const string Text = "text";

    /// <summary>图片（仅支持视觉的模型可用，按 DataContent 直接送入模型）</summary>
    public const string Image = "image";
}

/// <summary>附件引用：客户端只传 OssId 与展示元数据，服务端校验上传者归属后再读取内容，防止伪造 ossId 读取他人文件。</summary>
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

/// <summary>附件元数据 JSON（sys_ai_chat_turn.attachments_json）：读写共用同一序列化口径，只存 kind/ossId/name/mimeType，绝不存字节。</summary>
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

/// <summary>本轮临时采样参数覆盖：仅本轮生效、不落库、不影响会话绑定模型；缺省（null）用智能体发布快照值，校验复用 AiAgentConfigCodec.NormalizeParameters。</summary>
public sealed record AiSamplingOverride(
    double? Temperature = null,
    double? TopP = null,
    int? MaxOutputTokens = null,
    string? ReasoningEffort = null);

/// <summary>聊天请求（/ai/chat 与 /ai/chat/stream 共用）：SessionId 为空表示新会话（服务端生成并回传）；
/// ModelKey 为空表示用 Agent 发布快照中的模型；AgentId 为空表示内置系统助手（会话按 Agent 与发布版本隔离）；
/// KnowledgeBaseId 非空表示知识库作用域会话（检索范围恒为该单库，与 AgentId 互斥，同时提供按作用域冲突拒绝）。</summary>
/// <param name="PreviewAgentVersionId">草稿预览通道（仅 /ai/agent/preview-chat/stream 使用）：非 null 即进入预览模式，
/// 取该草稿版本快照，整轮不写会话/用量、不占配额、忽略客户端 sessionId、跳过长期记忆召回与上下文代际重置；正常对话恒为 null。</param>
public sealed record AiChatRequest(
string? SessionId,
IReadOnlyList<AiChatMessage> Messages,
string? ModelKey = null,
long? AgentId = null,
long? KnowledgeBaseId = null,
AiSamplingOverride? Override = null,
long? PreviewAgentVersionId = null,
AiAutoRunContext? AutoRun = null);

/// <summary>
/// 自动运行上下文（docs/PRD/AI智能体自动任务运行时方案.md）：仅由服务端运行时填充，交互请求恒为 null，
/// 聊天链路因此保持零行为变化。<paramref name="AutoExecutableWriteTools"/> 为任务级写工具白名单，
/// 空集合表示本次运行只读；记忆写入类工具无论是否命中白名单都会被剔除。
/// </summary>
public sealed record AiAutoRunContext(
    string RunKey,
    IReadOnlySet<string>? AutoExecutableWriteTools = null,
    int? MaxTurns = null)
{
    /// <summary>
    /// 本次运行最终尝试产出的待确认提案（仅服务端运行时读写，不参与 HTTP 序列化）。
    /// 自动运行引擎在调用前后通过该票据取回提案，交互链路恒为 null。
    /// </summary>
    [JsonIgnore]
    public AiPendingAction? PendingAction { get; set; }
}

/// <summary>回答引用的知识片段；历史重放时仍需按当前用户权限过滤。位置四元组供前端定位原文区间与页码跳转，
/// 落库格式由 AiCitationJson 承载（新增字段带默认值，旧数据可反序列化）。</summary>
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
/// 单次工具调用轨迹（自动运行审计用）：名称 + 结果摘要，顺序即调用顺序。
/// <para>
/// 非流式聚合响应不含逐调用计时，<paramref name="DurationMs"/> 仅在上游提供时才有值；
/// 交互式对话不写该轨迹（自动运行专用字段）。
/// </para>
/// </summary>
public sealed record AiToolCallTrace(
    string Name,
    string? ResultSummary = null,
    int? DurationMs = null);

/// <summary>聊天响应（会话 id + 助手回复 + 实际使用的上游模型名）。ModelKey 为实际服务的模型标识；
/// DegradedFrom 非空表示主模型在首字节前失败、已按有序链降级（如 m1→m2→m3），前端须提示，绝不静默换模型。</summary>
public sealed record AiChatReply(
    string SessionId,
    string Content,
    string Model,
    string? ModelKey = null,
    string? DegradedFrom = null,
    IReadOnlyList<AiChatCitation>? Citations = null,
    string? ReasoningContent = null,
    IReadOnlyList<string>? RecommendedQuestions = null,
    /// <summary>本轮生效的采样参数快照（含临时覆盖后的最终值，便于调试与回溯）</summary>
    AiAgentModelParameters? EffectiveParameters = null,
    /// <summary>本轮输入 token（上游未返回时为 0）；自动运行据此记账</summary>
    int InputTokens = 0,
    /// <summary>本轮输出 token；自动运行据此记账</summary>
    int OutputTokens = 0,
    /// <summary>本轮工具调用次数（自动运行轮次预算口径：调用次数为上界）</summary>
    int ToolCalls = 0,
    /// <summary>是否已越过本次运行的轮次预算（越限后模型应直接收口）</summary>
    bool BudgetExceeded = false,
    /// <summary>工具调用轨迹（仅自动运行填充；交互请求恒为空，保持既有行为不变）</summary>
    IReadOnlyList<AiToolCallTrace>? ToolCallTraces = null);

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

/// <summary>
/// 单个用量聚合行（运营看板一行）：<see cref="Dimension"/> 为模型时是「模型 + 场景」，
/// 为用户 / 部门维度时是该用户 / 部门在窗口内的全部调用；对话、索引、检索、记忆仍分开统计，
/// 避免后台任务成本混进对话指标；Scene 为空的历史行按对话归并。
/// </summary>
public sealed class AiUsageItem
{
    /// <summary>聚合维度（model / user / dept），前端据此切换列展示</summary>
    public string Dimension { get; set; } = "model";

    /// <summary>模型标识（仅模型维度有值）</summary>
    public string? ModelKey { get; set; }

    /// <summary>模型显示名（仅模型维度有值）</summary>
    public string? ModelName { get; set; }

    /// <summary>发起用户主键（仅用户维度有值）</summary>
    public long? UserId { get; set; }

    /// <summary>发起用户昵称（响应前按 UserId 翻译）</summary>
    [Translation(TranslationType.UserIdToNickname, Mapper = nameof(UserId))]
    public string? UserName { get; set; }

    /// <summary>发起部门主键（仅部门维度有值，来自用量行快照）</summary>
    public long? DeptId { get; set; }

    /// <summary>发起部门名称（响应前按 DeptId 翻译）</summary>
    [Translation(TranslationType.DeptIdToName, Mapper = nameof(DeptId))]
    public string? DeptName { get; set; }

    /// <summary>场景（对话 / 索引 / 检索 / 记忆）</summary>
    public string Scene { get; set; } = AiUsageScenes.Chat;

    public int Calls { get; set; }

    public int Failures { get; set; }

    public int InputTokens { get; set; }

    public int OutputTokens { get; set; }

    public int AvgDurationMs { get; set; }
}

/// <summary>用量总览（GET /ai/usage/overview）：Days 为统计窗口（含今天），成功率按调用次数计，降级次数单列。</summary>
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

/// <summary>
/// 单条用量明细（GET /ai/usage/records）：按总览「模型 + 场景」汇总行下钻。
/// 口径与总览一致——<see cref="IsSubCall"/> 为 true 的子智能体调用贡献 Token 但不计入调用次数；
/// Scene 为空的历史行与总览一样按对话归并；<see cref="UserName"/> 由翻译链路在响应前回填。
/// </summary>
public sealed class AiUsageRecord
{
    /// <summary>用量记录主键</summary>
    public long Id { get; set; }

    /// <summary>调用发生时间（UTC）</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>发起用户主键</summary>
    public long UserId { get; set; }

    /// <summary>发起用户昵称（响应前按 UserId 翻译，查不到时为空）</summary>
    [Translation(TranslationType.UserIdToNickname, Mapper = nameof(UserId))]
    public string? UserName { get; set; }

    /// <summary>发起部门主键（用量行快照；后台任务 / 历史行为空）</summary>
    public long? DeptId { get; set; }

    /// <summary>发起部门名称（响应前按 DeptId 翻译，查不到时为空）</summary>
    [Translation(TranslationType.DeptIdToName, Mapper = nameof(DeptId))]
    public string? DeptName { get; set; }

    /// <summary>模型标识</summary>
    public string ModelKey { get; set; } = string.Empty;

    /// <summary>模型名称快照</summary>
    public string? ModelName { get; set; }

    /// <summary>场景（chat / index / retrieval / memory；空值归入 chat）</summary>
    public string Scene { get; set; } = AiUsageScenes.Chat;

    /// <summary>是否成功</summary>
    public bool Success { get; set; }

    /// <summary>是否流式调用</summary>
    public bool Stream { get; set; }

    /// <summary>降级来源（未降级为空）</summary>
    public string? DegradedFrom { get; set; }

    /// <summary>输入 Token</summary>
    public int InputTokens { get; set; }

    /// <summary>输出 Token</summary>
    public int OutputTokens { get; set; }

    /// <summary>耗时（毫秒）</summary>
    public int DurationMs { get; set; }

    /// <summary>是否子智能体调用（贡献 Token，不计调用次数）</summary>
    public bool IsSubCall { get; set; }
}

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

/// <summary>AI 会话键约定（写入方与删除方共用同一合法性口径）</summary>
public static class AiSessionKeys
{
    /// <summary>会话标识最大长度（防止构造超长键拖垮缓存）</summary>
    public const int MaxSessionIdLength = 64;

    /// <summary>会话标识是否合法：非空、限长、不含 ':'（分隔符会破坏用户分区，如 "1:x" 会拼成别人的键）；写入与删除两侧同口径校验。</summary>
    public static bool IsValid(string? sessionId)
        => !string.IsNullOrWhiteSpace(sessionId)
           && sessionId.Length <= MaxSessionIdLength
           && !sessionId.Contains(':', StringComparison.Ordinal);
}

/// <summary>聊天客户端端口（对外契约，实现见 Infrastructure/Ai）：替换 Agent 实现不影响控制器与前端契约。</summary>
public interface IAiChatClient
{
    /// <summary>发送一次对话（非流式）</summary>
    Task<AiChatReply> ChatAsync(AiChatRequest request, CancellationToken ct = default);
}

/// <summary>待确认的 AI 工具动作：仅下发前端渲染确认卡片，真正写入由用户点击后调用确认端点完成。</summary>
/// <param name="ToolKey">提案来源工具的稳定授权键（<c>AiToolKeys.Business(name)</c> 等）：自动运行据此判定是否命中任务级写工具白名单；
/// 交互链路不使用该字段。</param>
public sealed record AiPendingAction(
[property: JsonPropertyName("id")] long Id,
[property: JsonPropertyName("title")] string Title,
[property: JsonPropertyName("format")] string Format,
[property: JsonPropertyName("summary")] string Summary,
[property: JsonPropertyName("actionKind")] string? ActionKind = null,
[property: JsonPropertyName("detailsJson")] string? DetailsJson = null,
[property: JsonPropertyName("toolKey")] string? ToolKey = null);

/// <summary>流式增量（SSE data 负载：sessionId / 增量文本 / 是否结束）。每帧带 ModelKey，首帧即可显示当前模型；
/// DegradedFrom 非空 = 本轮流式在首字节前降级（前端提示一次即可）；ScopeKind/ScopeId 标识本轮检索作用域（agent/knowledge），供历史会话恢复。</summary>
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

/// <summary>流式聊天端口：与 IAiChatClient 同一 Agent/会话实现，区别在于增量下发。</summary>
public interface IAiChatStreamClient
{
    /// <summary>流式对话（每个增量一个 chunk，最后一个 Done=true 携带会话 id）</summary>
    IAsyncEnumerable<AiChatStreamChunk> ChatStreamAsync(AiChatRequest request, CancellationToken ct = default);
}

/// <summary>内置工具服务（AIFunction 与 McpServerTool 共用同一实现，避免两套口径）：只暴露稳定文本结果，协议由调用方各自包装。</summary>
public interface IAiToolService
{
    /// <summary>当前登录用户信息（JSON 文本）</summary>
    string GetCurrentUserJson();

    /// <summary>服务端当前时间（JSON 文本）</summary>
    string GetServerTimeJson();
}
