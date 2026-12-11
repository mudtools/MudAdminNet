using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.AccessControl;
using MudAdmin.Modules.AiKnowledge.Domain;

using AiKnowledgeRow = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.Persistence;

/// <summary>
/// 知识库引用访问检查器
/// </summary>
public sealed class AiCitationAccessChecker(IFreeSql fsql, IAiAgentKnowledgeStore knowledgeStore,
    IAiAgentVersionDirectory versionDirectory, IAiKnowledgeAccessGuard accessGuard) : IAiCitationAccessChecker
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
        // 在"已发布 + 版本绑定"基础上再叠加当前用户的知识库可见性（所有者/授权/部门范围）。
        var candidateIds = visibleKnowledgeIds.ToArray();
        var allowedKnowledgeIds = (await (await accessGuard.ApplyVisibilityAsync(
                AiKnowledgeResourceAccess.ReadBit, ct))
            .Where(a => candidateIds.Contains(a.Id))
            .ToListAsync(a => a.Id, ct))
            .ToHashSet();
        if (allowedKnowledgeIds.Count == 0)
        {
            return [];
        }
        var chunkIds = citations.Select(a => a.ChunkId).Distinct().ToArray();
        var accessible = await fsql.Select<AiKnowledgeChunk, AiKnowledgeDocument, AiKnowledgeRow>()
            .InnerJoin<AiKnowledgeDocument>((chunk, document) => chunk.DocumentId == document.Id)
            .InnerJoin<AiKnowledgeRow>((chunk, knowledge) => chunk.KnowledgeId == knowledge.Id)
            // 与当轮绑定同口径：空正文占位块（BUG-01）不得作为可核查引用出现在历史会话里。
            .Where((chunk, document, knowledge) => chunkIds.Contains(chunk.Id)
                                                      && !string.IsNullOrEmpty(chunk.Content)
                                                      && allowedKnowledgeIds.Contains(chunk.KnowledgeId)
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
