namespace MudAdmin.Api.Contracts.Documents;

/// <summary>文档中心彻底删除前的知识库引用检查端口。</summary>
public interface IDocumentKnowledgeReferenceReader
{
    Task<bool> HasReferenceAsync(long documentId, CancellationToken ct = default);
}
