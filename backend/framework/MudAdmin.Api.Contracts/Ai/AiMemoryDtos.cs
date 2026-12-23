namespace MudAdmin.Api.Contracts.Ai;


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
/// <paramref name="UsedTokens"/> 为最近一次落库轮次的分类 token 之和（无快照时按保留历史与摘要估算）；
/// <paramref name="BudgetTokens"/> 优先取模型上下文窗口 token，未配置时为会话字符预算折算的 token 上界；
/// <paramref name="Compacted"/> 表示存在被裁剪历史（可能已生成摘要）；<paramref name="Breakdown"/> 首轮落库前为 null。
/// </summary>
public sealed record AiContextUsage(
    int UsedTokens,
    int BudgetTokens,
    double Percent,
    bool Compacted,
    int SummaryTokens,
    int RetainedTurns,
    int RetainedMessages,
    IReadOnlyList<AiContextUsageCategory>? Breakdown = null);
