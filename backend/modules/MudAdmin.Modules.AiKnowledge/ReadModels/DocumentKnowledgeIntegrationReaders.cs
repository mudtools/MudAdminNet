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
            // 直传文档的 SourceDocumentId 为 NULL，NULL > 0 / NULL = @id 都不成立，天然被排除。
            .Where((document, knowledge) => document.SourceDocumentId != null
                                           && documentIds.Contains(document.SourceDocumentId ?? 0))
            .ToListAsync((document, knowledge) => new DocumentKnowledgeImportStatus(
                document.SourceDocumentId ?? 0, document.KnowledgeId, knowledge.Name, document.Status,
                document.LastError), ct);
    }
}

/// <summary>AiKnowledge 对文档中心的引用检查适配器。</summary>
public sealed class AiKnowledgeDocumentReferenceReader(IFreeSql fsql) : IDocumentKnowledgeReferenceReader
{
    public Task<bool> HasReferenceAsync(long documentId, CancellationToken ct = default)
        => fsql.Select<AiKnowledgeDocument>().Where(a => a.SourceDocumentId == documentId).AnyAsync(ct);
}
