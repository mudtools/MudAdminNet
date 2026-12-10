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

    /// <summary>短期记忆（一次性事实；写入必须带过期时间，1 小时–7 天）</summary>
    public const string ShortTerm = "short_term";

    /// <summary>用户指正（可被 delete_memory 优先清理）</summary>
    public const string Feedback = "feedback";

    /// <summary>全部合法取值</summary>
    public static IReadOnlyList<string> All { get; } =
        [Preference, Fact, Task, Other, ShortTerm, Feedback];

    /// <summary>是否合法取值</summary>
    public static bool IsValid(string? value)
        => value is Preference or Fact or Task or Other or ShortTerm or Feedback;
}

/// <summary>
/// 用户记忆条目（GET /ai/memory/list）：管理端只读展示脱敏后的内容，
/// 个人记忆接口按当前用户过滤，越权与不存在同语义。
/// <para>
/// <c>IsEnabled</c> / <c>IsExpired</c> 为 <b>派生字段</b>（由 TimeProvider 计算，不落库）：
/// 治理页据此展示"有效 / 已过期 / 已停用"三态，避免停用或过期记忆被当成正常项。
/// </para>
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
    DateTime? UpdateTime,
    bool IsEnabled,
    bool IsExpired);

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

/// <summary>新增/合并结果（POST /ai/memory）：<c>Merged=true</c> 表示命中近似重复并更新了既有记忆。</summary>
public sealed record AiMemorySaveResult(long Id, bool Merged);

/// <summary>记忆配额（GET /ai/memory/quota）：<c>Used</c> 为活跃条数（启用且未过期），<c>Limit</c> 为单用户上限。</summary>
public sealed record AiMemoryQuotaVo(long Used, long Limit);

/// <summary>批量遗忘记忆（DELETE /ai/memory/batch）。</summary>
public sealed record AiMemoryBatchDeleteRequest(IReadOnlyList<long> Ids);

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
