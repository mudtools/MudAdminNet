using FreeSql;

using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Domain;
using AiKnowledgeEntity = MudAdmin.Modules.AiKnowledge.Domain.AiKnowledge;

namespace MudAdmin.Modules.AiKnowledge.ReadModels;

/// <summary>AiKnowledge 对文档中心的导入状态只读适配器。</summary>
public sealed class AiKnowledgeDocumentImportReader(IFreeSql fsql) : IDocumentKnowledgeImportReader
{
    public async Task<IReadOnlyList<DocumentKnowledgeImportStatus>> GetByDocumentIdsAsync(
        IReadOnlyCollection<long> documentIds, CancellationToken ct = default)
    {
        if (documentIds.Count == 0)
        {
            return [];
        }
        return await fsql.Select<AiKnowledgeDocument, AiKnowledgeEntity>()
            .InnerJoin<AiKnowledgeEntity>((document, knowledge) => document.KnowledgeId == knowledge.Id)
            .Where((document, knowledge) => document.SourceDocumentId > 0
                                           && documentIds.Contains(document.SourceDocumentId))
            .ToListAsync((document, knowledge) => new DocumentKnowledgeImportStatus(
                document.SourceDocumentId, document.KnowledgeId, knowledge.Name, document.Status,
                document.LastError), ct);
    }
}

/// <summary>AiKnowledge 对文档中心的引用检查适配器。</summary>
public sealed class AiKnowledgeDocumentReferenceReader(IFreeSql fsql) : IDocumentKnowledgeReferenceReader
{
    public Task<bool> HasReferenceAsync(long documentId, CancellationToken ct = default)
        => fsql.Select<AiKnowledgeDocument>().Where(a => a.SourceDocumentId == documentId).AnyAsync(ct);
}
