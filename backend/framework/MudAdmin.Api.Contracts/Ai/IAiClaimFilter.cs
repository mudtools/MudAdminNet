namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// Claim Filter 请求（FR-E.3 / ALG-9）：完整答案 + 本轮实际注入片段。
/// <see cref="Evidence"/> 与交给 <see cref="IAiCitationBinder"/> 的集合同源，
/// 判定与引用使用同一证据集合。
/// </summary>
public sealed record AiClaimFilterRequest(
    long UserId,
    string Answer,
    IReadOnlyList<AiChatCitation> Evidence);

/// <summary>
/// Claim Filter 结果：<see cref="RemovedSentences"/> 为被改写为「根据资料无法确认」的句子数；
/// <see cref="Degraded"/> 表示删除比例超过护栏后整答案回退；
/// <see cref="Warnings"/> 为 Warning 档下的无证据断言提示（不篡改原文，仅提示）。
/// </summary>
public sealed record AiClaimFilterResult(
    string Answer,
    int TotalSentences,
    int RemovedSentences,
    bool Degraded,
    string? Reason = null,
    IReadOnlyList<string>? Warnings = null)
{
    /// <summary>无提示时的空集合视图，避免调用方判空。</summary>
    public IReadOnlyList<string> WarningList => Warnings ?? [];
}

/// <summary>
/// 答案 Claim Filter 端口（ALG-9）：逐句与证据块做相关性判定，低相关句改写或删除。
/// <para>
/// 默认关闭；只在总开关开启且库级开关（或智能体模式）启用时执行。
/// 失败一律返回原答案（不抛业务异常），仅调用方自身取消时随主流程终止。
/// </para>
/// </summary>
public interface IAiClaimFilter
{
    Task<AiClaimFilterResult> FilterAsync(AiClaimFilterRequest request, CancellationToken ct = default);
}

/// <summary>
/// 知识模块对 Claim Filter 的库级门禁（FR-E.3）：按引用涉及的库解析是否启用。
/// 实现放在 AIKnowledge 模块（需要读库级配置），框架侧只依赖本端口。
/// </summary>
public interface IAiKnowledgeClaimFilterScope
{
    /// <summary>任一涉及库显式开启即返回 true；无库级声明或模块缺失时为 false。</summary>
    Task<bool> IsEnabledAsync(IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default);
}
