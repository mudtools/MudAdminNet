namespace MudAdmin.Api.Contracts.Documents;

/// <summary>文档在某个知识库中的导入状态。</summary>
public sealed record DocumentKnowledgeImportStatus(
    long DocumentId,
    long KnowledgeId,
    string KnowledgeName,
    string Status,
    string? LastError = null);

/// <summary>文档中心读取 AiKnowledge 导入状态的只读端口，禁止跨模块直查知识库表。</summary>
public interface IDocumentKnowledgeImportReader
{
    Task<IReadOnlyList<DocumentKnowledgeImportStatus>> GetByDocumentIdsAsync(
        IReadOnlyCollection<long> documentIds,
        CancellationToken ct = default);
}
