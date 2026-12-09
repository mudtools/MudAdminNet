using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiKnowledge.Application.Ports;
using MudAdmin.Modules.AiKnowledge.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiKnowledge.Application.AccessControl;

/// <summary>
/// 绑定守卫：知识库必须存在、启用，且当前用户具备 ReadBit（原文读取）权限。
/// 不满足时统一返回"知识库不存在或无权访问"，不泄露资源是否存在。
/// </summary>
public sealed class AiKnowledgeBindingAuthorizer(
    IAiKnowledgeRepository repository,
    IAiKnowledgeAccessGuard accessGuard) : IAiKnowledgeBindingAuthorizer
{
    public async Task EnsureCanBindAsync(IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default)
    {
        foreach (var knowledgeId in knowledgeIds.Distinct())
        {
            var entity = await repository.GetAsync(knowledgeId, ct);
            if (entity is null
                || !string.Equals(entity.Status, AiKnowledgeStatus.Enabled, StringComparison.Ordinal)
                || !await accessGuard.CanAccessAsync(knowledgeId, AiKnowledgeResourceAccess.ReadBit, ct))
            {
                throw new ServiceException("知识库不存在或无权访问");
            }
        }
    }
}
