namespace MudAdmin.Application.Ai.Ports;

/// <summary>
/// 提示词引用汇总（派生读模型，docs/需求说明-05-AI.md §5.2.1）。
/// <para>
/// 唯一真相是智能体配置 JSON 里的 <c>prompt.promptKey / prompt.version</c> 与发布快照的
/// <c>prompt.promptKey</c>；本对象只是解析结果的视图，<b>不得</b>被当作可写的第二真相。
/// </para>
/// </summary>
/// <param name="Draft">草稿引用数（删除时应拦截）</param>
/// <param name="DraftPinnedStale">草稿锁定旧版本数（提示词改版后其发布必然报版本冲突）</param>
/// <param name="Published">已发布/归档快照引用数（正文已冻结，删除无影响）</param>
public sealed record AiPromptReferenceSummary(int Draft, int DraftPinnedStale, int Published)
{
    /// <summary>无任何引用（列表展示为「未引用」）。</summary>
    public static AiPromptReferenceSummary None { get; } = new(0, 0, 0);
}

/// <summary>单条引用明细：用于详情页「引用」页签与删除拦截消息。</summary>
/// <param name="Scope">Draft / Published / Archived</param>
/// <param name="PinnedVersion">草稿锁定的提示词版本；已发布快照为冻结版本号，归档同为冻结版本号</param>
public sealed record AiPromptReferenceItem(
    long AgentId,
    string AgentKey,
    string AgentName,
    string Scope,
    int? PinnedVersion);

/// <summary>引用作用域常量（前后端展示与拦截判定共用）。</summary>
public static class AiPromptReferenceScopes
{
    public const string Draft = "Draft";
    public const string Published = "Published";
    public const string Archived = "Archived";
}

/// <summary>
/// 提示词引用读取端口（Application）：实现负责解析智能体配置 JSON，聚合为计数与明细。
/// 只读，不缓存（列表一次查询覆盖本页全部 key，避免 N+1）。
/// </summary>
public interface IAiPromptReferenceReader
{
    /// <summary>批量汇总；未出现的 key 视为 <see cref="AiPromptReferenceSummary.None"/>。</summary>
    Task<IReadOnlyDictionary<string, AiPromptReferenceSummary>> GetSummariesAsync(
        IReadOnlyCollection<string> promptKeys, CancellationToken ct = default);

    /// <summary>单条提示词的引用明细（草稿优先，其次已发布、归档）。</summary>
    Task<IReadOnlyList<AiPromptReferenceItem>> GetReferencesAsync(string promptKey,
        CancellationToken ct = default);
}
