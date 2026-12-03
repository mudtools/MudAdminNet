using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;

namespace MudAdmin.Modules.AiKnowledge.Persistence;

public sealed class AiKnowledgeContentReader(
    IFreeSql fsql,
    IAiKnowledgeRepository repository,
    IAiAgentKnowledgeStore knowledgeStore,
    IAiKnowledgeAccessGuard accessGuard,
    IStoredFileReader storedFileReader) : IAiKnowledgeContentReader
{
    public async Task<AiKnowledgeFileContent?> GetForUserAsync(long userId, bool isAdmin, long knowledgeId,
        long documentId, CancellationToken ct = default)
    {
        if (userId <= 0)
        {
            return null;
        }
        var visibleKnowledgeIds = (await knowledgeStore.ListPublishedKnowledgeIdsAsync(ct)).ToHashSet();
        if (!visibleKnowledgeIds.Contains(knowledgeId))
        {
            return null;
        }
        if (!await accessGuard.CanAccessAsync(knowledgeId, AiKnowledgeResourceAccess.ReadBit, ct))
        {
            return null;
        }
        var knowledge = await repository.GetAsync(knowledgeId, ct);
        if (knowledge is null || knowledge.Status != AiKnowledgeStatus.Enabled)
        {
            return null;
        }
        var document = await fsql.Select<AiKnowledgeDocument>()
            .Where(a => a.Id == documentId && a.KnowledgeId == knowledgeId
                        && a.Status == AiKnowledgeDocumentStatus.Ready).FirstAsync(ct);
        if (document is null)
        {
            return null;
        }
        var stored = await storedFileReader.ReadAsync(document.OssId, ct);
        return stored is null
            ? null
            : new AiKnowledgeFileContent(document.OssId, document.FileName, document.ContentType,
                new MemoryStream(stored.Content, writable: false));
    }
}
