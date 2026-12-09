using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Documents;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.AccessControl;

/// <summary>文档中心导入前的目标知识库校验：存在性/可见性、启停、<c>edit</c> 授权。</summary>
public sealed class AiKnowledgeDocumentImportAuthorizer(
    IAiKnowledgeAccessGuard accessGuard,
    IAiKnowledgeRepository repository)
    : IDocumentKnowledgeImportAuthorizer
{
    public async Task EnsureCanImportAsync(IReadOnlyCollection<long> knowledgeIds,
        CancellationToken ct = default)
    {
        foreach (var knowledgeId in knowledgeIds.Distinct())
        {
            // 仓储 GetAsync 已叠加可见性：无权与不存在一律得到 null，不泄露"该库存在但无权"。
            var knowledge = await repository.GetAsync(knowledgeId, ct)
                            ?? throw new ServiceException("知识库不存在或无权访问");
            // 停用库不再接收新增内容：否则接口成功但列表永远不出现该行（仓储会静默过滤掉）。
            if (knowledge.Status != AiKnowledgeStatus.Enabled)
            {
                throw new ServiceException($"知识库「{knowledge.Name}」已停用，请先启用后再导入文档");
            }
            await accessGuard.EnsureAsync(knowledgeId, AiKnowledgeResourceAccess.EditBit, ct);
        }
    }
}
