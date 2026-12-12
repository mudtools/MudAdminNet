using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.DocumentLibrary.Application.Ports;

namespace MudAdmin.Modules.DocumentLibrary.Persistence;

/// <summary>导入事件与彻底删除通过同一文档行锁串行化，避免引用检查后出现新引用。</summary>
public sealed class DocumentKnowledgeImportGuard(IDocumentRepository documents) : IDocumentKnowledgeImportGuard
{
    public async Task<bool> LockAvailableAsync(long documentId, CancellationToken ct = default)
        => await documents.GetForUpdateAsync(documentId, ct: ct) is not null;
}
