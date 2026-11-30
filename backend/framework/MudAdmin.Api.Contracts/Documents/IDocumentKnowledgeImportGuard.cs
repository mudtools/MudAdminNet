namespace MudAdmin.Api.Contracts.Documents;

/// <summary>文档中心向知识库导入事件提供的并发门禁：与彻底删除共用文档行锁。</summary>
public interface IDocumentKnowledgeImportGuard
{
    Task<bool> LockAvailableAsync(long documentId, CancellationToken ct = default);
}
