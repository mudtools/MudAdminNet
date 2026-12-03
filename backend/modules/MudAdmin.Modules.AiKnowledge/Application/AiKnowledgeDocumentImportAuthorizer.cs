using MudAdmin.Api.Contracts.Documents;

namespace MudAdmin.Modules.AiKnowledge.Application;

/// <summary>文档中心导入前的目标知识库 <c>edit</c> 授权校验。</summary>
public sealed class AiKnowledgeDocumentImportAuthorizer(IAiKnowledgeAccessGuard accessGuard)
    : IDocumentKnowledgeImportAuthorizer
{
    public async Task EnsureCanImportAsync(IReadOnlyCollection<long> knowledgeIds,
        CancellationToken ct = default)
    {
        foreach (var knowledgeId in knowledgeIds.Distinct())
        {
            await accessGuard.EnsureAsync(knowledgeId, AiKnowledgeResourceAccess.EditBit, ct);
        }
    }
}
