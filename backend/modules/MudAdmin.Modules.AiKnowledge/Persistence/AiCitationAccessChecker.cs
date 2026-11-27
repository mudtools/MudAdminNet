using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Domain;
using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Persistence;

public sealed class AiCitationAccessChecker(IFreeSql fsql, IAiAgentKnowledgeStore knowledgeStore,
    IAiAgentVersionDirectory versionDirectory) : IAiCitationAccessChecker
{
    public async Task<IReadOnlyList<AiChatCitation>> FilterAsync(long userId, long? agentId,
        long? agentVersionId, IReadOnlyList<AiChatCitation> citations, CancellationToken ct = default)
    {
        if (userId <= 0 || agentId is not > 0 || agentVersionId is not > 0 || citations.Count == 0)
        {
            return [];
        }

        var versions = await versionDirectory.ListActiveVersionsAsync(ct);
        if (!versions.Any(version => version.AgentId == agentId
                                     && version.AgentVersionId == agentVersionId
                                     && string.Equals(version.Status, "Published", StringComparison.Ordinal)))
        {
            return [];
        }

        var visibleKnowledgeIds = (await knowledgeStore.GetIdsAsync(agentVersionId.Value, ct)).ToHashSet();
        var chunkIds = citations.Select(a => a.ChunkId).Distinct().ToArray();
        var accessible = await fsql.Select<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeRow>()
            .InnerJoin<AiKnowledgeDocument>((chunk, document) => chunk.DocumentId == document.Id)
            .InnerJoin<AiKnowledgeRow>((chunk, knowledge) => chunk.KnowledgeId == knowledge.Id)
            .Where((chunk, document, knowledge) => chunkIds.Contains(chunk.Id)
                                                      && visibleKnowledgeIds.Contains(chunk.KnowledgeId)
                                                      && document.Status == AiKnowledgeDocumentStatus.Ready
                                                      && knowledge.Status == AiKnowledgeStatus.Enabled)
            .ToListAsync((chunk, document, knowledge) => new
            {
                chunk.Id,
                chunk.KnowledgeId,
                chunk.DocumentId
            }, ct);
        var keys = accessible.Select(a => (a.KnowledgeId, a.Id, a.DocumentId)).ToHashSet();
        return citations.Where(a => keys.Contains((a.KnowledgeId, a.ChunkId, a.DocumentId))).ToArray();
    }
}
