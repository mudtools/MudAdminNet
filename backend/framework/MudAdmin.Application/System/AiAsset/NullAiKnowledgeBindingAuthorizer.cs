using MudAdmin.Api.Contracts.Ai;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System.AiAsset;

/// <summary>
/// 未装配知识库模块宿主的授权空实现：绑定知识库必须失败，避免"能保存却无权读取"的引用进入版本历史。
/// </summary>
internal sealed class NullAiKnowledgeBindingAuthorizer : IAiKnowledgeBindingAuthorizer
{
    public Task EnsureCanBindAsync(IReadOnlyCollection<long> knowledgeIds, CancellationToken ct = default)
        => throw new ServiceException("知识库模块未启用，无法绑定知识库");
}
