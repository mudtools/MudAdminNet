using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Modules.AiKnowledge.Application.Commands;

internal static class AiKnowledgeReferenceText
{
    public static async Task<AiKnowledgeReferenceSummary> GetSummaryAsync(IAiAgentKnowledgeStore store,
        long knowledgeId, CancellationToken ct)
    {
        var summaries = await store.GetReferenceSummariesAsync([knowledgeId], ct);
        return summaries.TryGetValue(knowledgeId, out var summary)
            ? summary
            : new AiKnowledgeReferenceSummary(knowledgeId, 0, 0, 0, [], [], []);
    }

    public static string Format(AiKnowledgeReferenceSummary summary, string scope, string action)
    {
        var references = scope == "已发布"
            ? summary.PublishedReferences
            : [.. summary.DraftReferences, .. summary.PublishedReferences];
        var names = references
            .Select(item => $"{item.AgentName}（版本 {item.VersionNo}）")
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var detail = names.Length == 0 ? "未知智能体" : string.Join("、", names);
        var total = scope == "已发布" ? summary.PublishedCount : summary.DraftCount + summary.PublishedCount;
        return scope == "已发布"
            ? $"知识库仍被 {total} 个已发布智能体版本引用：{detail}；请先处理相关智能体的已发布引用后再{action}"
            : $"知识库仍被 {total} 个智能体版本引用（草稿 {summary.DraftCount} / 已发布 {summary.PublishedCount}）：{detail}；请先发布或丢弃草稿后再{action}";
    }
}
