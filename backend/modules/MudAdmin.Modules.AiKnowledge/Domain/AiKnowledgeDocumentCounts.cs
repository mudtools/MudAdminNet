using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Modules.AiKnowledge.Domain;

/// <summary>
/// 知识文档四类计数的<b>唯一口径</b>：治理端列表页、文档工作台摘要、业务端目录详情共用。
/// </summary>
/// <remarks>
/// 规则与改造前逐位一致，三项<b>允许重叠</b>（不要改成互斥分桶，否则历史页面数字会变）：
/// <list type="bullet">
/// <item><c>Ready</c>：<c>status == Ready</c>（本地分段就绪，不代表向量已同步）。</item>
/// <item><c>Failed</c>：<c>status == Failed</c> 或 <c>vectorSyncStatus == Failed</c>。</item>
/// <item><c>Syncing</c>：<c>status ∈ {Pending, Processing}</c> 或 <c>vectorSyncStatus ∈ {Pending, Syncing}</c>；
/// 已取消（<c>Cancelled</c>）不计入，否则取消瞬间会因向量位回落到 Pending 被误报为「同步中」。</item>
/// </list>
/// <c>Ready + Syncing</c>（本地就绪、向量仍在同步）同时计入两项，这是既有页面的既有表现。
/// </remarks>
public readonly record struct AiKnowledgeDocumentCounts(int Total, int Ready, int Failed, int Syncing)
{
    public static readonly AiKnowledgeDocumentCounts Empty = new(0, 0, 0, 0);

    /// <summary>按 SQL 分组结果汇总：<c>(status, vectorSyncStatus, count)</c>。</summary>
    public static AiKnowledgeDocumentCounts FromGroups(
        IEnumerable<(string Status, string? VectorSyncStatus, int Count)> groups)
    {
        var total = 0;
        var ready = 0;
        var failed = 0;
        var syncing = 0;
        foreach (var (status, vectorSyncStatus, count) in groups)
        {
            if (count <= 0)
            {
                continue;
            }

            total += count;
            if (IsReady(status))
            {
                ready += count;
            }

            if (IsFailed(status, vectorSyncStatus))
            {
                failed += count;
            }

            if (IsSyncing(status, vectorSyncStatus))
            {
                syncing += count;
            }
        }

        return new AiKnowledgeDocumentCounts(total, ready, failed, syncing);
    }

    /// <summary>按行汇总（列表页/详情页已把行拉进内存时使用）。</summary>
    public static AiKnowledgeDocumentCounts FromRows(
        IEnumerable<(string Status, string? VectorSyncStatus)> rows)
        => FromGroups(rows
            .GroupBy(row => (row.Status, row.VectorSyncStatus))
            .Select(group => (group.Key.Status, group.Key.VectorSyncStatus, group.Count())));

    internal static bool IsReady(string status) => status == AiKnowledgeDocumentStatus.Ready;

    internal static bool IsFailed(string status, string? vectorSyncStatus)
        => status == AiKnowledgeDocumentStatus.Failed
           || vectorSyncStatus == AiKnowledgeVectorSyncStatus.Failed;

    internal static bool IsSyncing(string status, string? vectorSyncStatus)
        => status != AiKnowledgeDocumentStatus.Cancelled
           && (status is AiKnowledgeDocumentStatus.Pending or AiKnowledgeDocumentStatus.Processing
               || vectorSyncStatus is AiKnowledgeVectorSyncStatus.Pending or AiKnowledgeVectorSyncStatus.Syncing);
}
