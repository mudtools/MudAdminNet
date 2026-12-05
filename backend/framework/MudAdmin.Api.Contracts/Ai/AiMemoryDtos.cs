namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 智能体长期记忆类型（稳定小写码，前端无需做数字/字符串转换）。
/// 类型创建后不可修改；新增取值必须同步服务端校验与前端展示。
/// </summary>
public static class AiMemoryTypes
{
    /// <summary>偏好（回答风格、语言、格式等）</summary>
    public const string Preference = "preference";

    /// <summary>稳定事实（用户身份、组织、习惯等）</summary>
    public const string Fact = "fact";

    /// <summary>任务/约束（本轮任务的目标与限制）</summary>
    public const string Task = "task";

    /// <summary>其他</summary>
    public const string Other = "other";

    /// <summary>是否合法取值</summary>
    public static bool IsValid(string? value) => value is Preference or Fact or Task or Other;
}

/// <summary>
/// 用户记忆条目（GET /ai/memory/list）：管理端只读展示脱敏后的内容，
/// 个人记忆接口按当前用户过滤，越权与不存在同语义。
/// </summary>
public sealed record AiMemoryItem(
    long Id,
    long? AgentId,
    string MemoryType,
    string Content,
    string? Keywords,
    int Importance,
    DateTime? ExpireTime,
    string Status,
    DateTime? CreateTime,
    DateTime? UpdateTime);

/// <summary>新增记忆（POST /ai/memory）</summary>
public sealed record AiMemoryCreateRequest(
    string MemoryType,
    string Content,
    string? Keywords = null,
    int? Importance = null,
    DateTime? ExpireTime = null,
    long? AgentId = null);

/// <summary>更正记忆（PUT /ai/memory/{id}）；类型不可改。</summary>
public sealed record AiMemoryUpdateRequest(
    string Content,
    string? Keywords = null,
    int? Importance = null,
    DateTime? ExpireTime = null);

/// <summary>
/// 上下文用量（GET /ai/session/{sessionId}/context-usage）：
/// <paramref name="UsedTokens"/> 按当前 tokenizer 估算；<paramref name="BudgetTokens"/> 为字符预算折算的 token 上界；
/// <paramref name="Compacted"/> 表示存在被裁剪历史（可能已生成摘要）；<paramref name="SummaryTokens"/> 为库内摘要的估算 token。
/// </summary>
public sealed record AiContextUsage(
    int UsedTokens,
    int BudgetTokens,
    double Percent,
    bool Compacted,
    int SummaryTokens,
    int RetainedTurns,
    int RetainedMessages);
