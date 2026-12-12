using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Infrastructure.Abstractions.Security;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>
/// 人工发起授权：统一资源授权求值（受阻模式 + 分类继承），
/// 未配置的流程按 WorkflowStartScopeOptions.UnconfiguredPolicy 兜底。
/// </summary>
public sealed class WorkflowStartAuthorizer(
    IResourceGrantService grants,
    IResourceAccessContextFactory accessContextFactory,
    ISystemDirectory directory,
    ICurrentUser currentUser,
    IOptions<WorkflowStartScopeOptions> options)
    : IWorkflowStartAuthorizer
{
    public async Task<IReadOnlyList<long>> GetVisibleDefinitionIdsAsync(
        IReadOnlyCollection<long> candidateIds, CancellationToken ct = default)
    {
        var ids = candidateIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }
        if (currentUser.IsAdmin)
        {
            return ids;
        }

        var userId = currentUser.UserId ?? throw new NotLoginException();
        if (!(await directory.GetEnabledUserIdsAsync([userId], ct)).Contains(userId))
        {
            return [];
        }

        var descriptor = WorkflowResourceAccess.Definition;
        var context = await accessContextFactory.CreateAsync(descriptor, ct);
        var decisions = await grants.EvaluateAsync(descriptor, ids, context, WorkflowResourceAccess.StartBit, ct);
        return ids.Where(id =>
        {
            var decision = decisions[id];
            return decision.Granted
                   || !decision.Configured && options.Value.AllowsEveryoneByDefault;
        }).ToArray();
    }

    public async Task EnsureCanStartAsync(long definitionId, CancellationToken ct = default)
    {
        if (currentUser.IsAdmin)
        {
            return;
        }
        var visible = await GetVisibleDefinitionIdsAsync([definitionId], ct);
        if (!visible.Contains(definitionId))
        {
            throw new ServiceException(HttpStatus.Forbidden, "无权发起该流程");
        }
    }
}
