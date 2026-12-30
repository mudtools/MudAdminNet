using System.Text.Json;
using System.Text.Json.Serialization;

using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Api.Contracts.AI;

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

    /// <summary>graph 运行已挂起等待人工填表/审批（非流式路径用错误码表达待办，流式路径用 phase=waiting_user）</summary>
    public const string WaitingUser = "waiting_user";

    /// <summary>编排运行不存在或无权访问（resume/pending 端点）</summary>
    public const string WorkflowRunNotFound = "workflow_run_not_found";

    /// <summary>恢复被拒绝：三元组与当前发布快照不一致、幂等键不匹配或缺少检查点</summary>
    public const string WorkflowResumeRejected = "workflow_resume_rejected";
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
// 仅服务端运行时构造与传递：HTTP 反序列化与序列化都不暴露该字段，防止客户端伪造自动运行上下文
[property: JsonIgnore] AiAutoRunContext? AutoRun = null,
// 仅服务端填充的交互运行标识（控制器登记后写回；引擎按此关联既有句柄）
[property: JsonIgnore] long? ChatRunId = null);

/// <summary>
/// 自动运行上下文（docs/需求说明-05-AI.md）：仅由服务端运行时填充，交互请求恒为 null，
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
    /// <summary>本轮助手消息 seq（落库成功后填充，供结束帧与即时反馈定位；失败/零产出为 null）</summary>
    int? AssistantSeq = null,
    /// <summary>服务端完成时间（UTC）；元信息时间以此为准</summary>
    DateTime? CompletedAt = null,
    /// <summary>本轮耗时毫秒</summary>
    int? DurationMs = null,
    /// <summary>本轮工具调用次数（自动运行轮次预算口径：调用次数为上界）</summary>
    int ToolCalls = 0,
    /// <summary>是否已越过本次运行的轮次预算（越限后模型应直接收口）</summary>
    bool BudgetExceeded = false,
    /// <summary>工具调用轨迹（仅自动运行填充；交互请求恒为空，保持既有行为不变）</summary>
    IReadOnlyList<AiToolCallTrace>? ToolCallTraces = null,
    /// <summary>Push 运行标识：仅长任务/自动运行轮次非空，供前端定位纠偏/停止入口；交互短问答为 null。</summary>
    [property: JsonPropertyName("pushRunId")] long? PushRunId = null);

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
[property: JsonPropertyName("toolKey")] string? ToolKey = null,
/// <summary>
/// 所属编排运行 id（仅 graph 挂起帧携带）；交互链路的工具确认动作恒为 null。
/// </summary>
[property: JsonPropertyName("runId")] long? RunId = null,
/// <summary>产生挂起的编排节点 id（graph 续跑定位用；config 模式恒 null）。</summary>
[property: JsonPropertyName("nodeId")] string? NodeId = null,
/// <summary>表单 schema JSON（<c>user_fillup</c> 挂起时下发；审批/工具提案恒 null）。</summary>
[property: JsonPropertyName("formSchemaJson")] string? FormSchemaJson = null,
/// <summary>必填字段名（<c>user_fillup</c> 校验用；审批/工具提案恒空）。</summary>
[property: JsonPropertyName("requiredFields")] IReadOnlyList<string>? RequiredFields = null);

/// <summary>
/// SSE 相位常量：与既有阶段取值（answer/reasoning/citations/no_hit 等）同源维护，
/// 新增相位必须同步前端分流表与契约用例。
/// </summary>
public static class AiChatStreamPhases
{
    /// <summary>
    /// 挂起等待人工填表/审批：本帧 <see cref="AiChatStreamChunk.PendingAction"/> 携带 runId、
    /// 节点 id、表单 schema / 提案明细；断线重连按 runId 拉取快照可重渲染同一待办卡片。
    /// </summary>
    public const string WaitingUser = "waiting_user";

    /// <summary>运行中纠偏已在安全边界注入：携带被消费的纠偏消息摘要，历史保留、本轮续跑。</summary>
    public const string PreemptApplied = "preempt_applied";

    /// <summary>分级停止已生效：保留部分产物并结束本轮（graceful / immediate 同帧，细节见状态行）。</summary>
    public const string Stopped = "stopped";

    /// <summary>纠偏信号超过有效窗口未被安全边界消费：本轮忽略并显式告知，避免用户以为纠偏已生效。</summary>
    public const string PreemptIgnored = "preempt_ignored";
}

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
    /// <summary>引用审计摘要（仅 citations 帧携带）：可信度角标与运营统计口径，只含计数与档位、不含正文</summary>
    [property: JsonPropertyName("audit")] AiCitationAuditSummary? Audit = null,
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
    [property: JsonPropertyName("subAgent")] AiSubAgentCallInfo? SubAgent = null,
    /// <summary>本轮助手消息 seq（done 帧携带）：供即时反馈定位到当轮消息；落库失败时缺省，前端不显示反馈入口</summary>
    [property: JsonPropertyName("assistantSeq")] int? AssistantSeq = null,
    /// <summary>服务端完成时间（UTC，done 帧携带）：元信息时间以此为准，缺失兜底本地时间</summary>
    [property: JsonPropertyName("completedAt")] DateTime? CompletedAt = null,
    /// <summary>本轮输入 token（done 帧携带）</summary>
    [property: JsonPropertyName("inputTokens")] int? InputTokens = null,
    /// <summary>本轮输出 token（done 帧携带）</summary>
    [property: JsonPropertyName("outputTokens")] int? OutputTokens = null,
    /// <summary>本轮耗时毫秒（done 帧携带）</summary>
    [property: JsonPropertyName("durationMs")] int? DurationMs = null,
    /// <summary>Push 运行标识（仅长任务/自动运行轮次携带）：供前端在纠偏/停止时定位 runId</summary>
    [property: JsonPropertyName("pushRunId")] long? PushRunId = null,
    /// <summary>编排节点 id（仅 graph 节点开始/完成/失败相位帧携带）：供前端画布定位执行节点</summary>
    [property: JsonPropertyName("nodeId")] string? NodeId = null);

/// <summary>
/// 压缩记录来源：<paramref name="Trigger"/> = 达 token 阈值主动压缩；
/// <paramref name="Passive"/> = 未达阈值但因字符预算被动裁剪（只记一次）。
/// </summary>
public static class AiCompactionSources
{
    public const string Trigger = "trigger";
    public const string Passive = "passive";

    public static bool IsValid(string? value) => value is Trigger or Passive;
}

/// <summary>
/// 会话压缩记录视图（<c>sys_ai_chat_compaction</c>）：供会话「详情」抽屉展示。
/// </summary>
public sealed record AiChatCompactionItem(
    long Id,
    string SessionId,
    string? ModelKey,
    long? AgentId,
    long? AgentVersionId,
    long ThroughSeq,
    string Summary,
    int DroppedTurns,
    string Source,
    DateTime CreatedTime);
