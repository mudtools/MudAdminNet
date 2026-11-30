using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.Workflow.Persistence;

/// <summary>人工发起授权：实时读取用户目录与有效范围，按并集匹配。</summary>
public sealed class WorkflowStartAuthorizer(
    IFlowStartScopeRepository scopes,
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

        var rows = await scopes.GetEffectiveForDefinitionsAsync(ids, ct);
        var configured = rows.Select(row => row.DefinitionId).ToHashSet();
        var visible = ids.Where(id => !configured.Contains(id) && options.Value.AllowsEveryoneByDefault)
            .ToHashSet();
        var relevant = rows.Where(row => visible.Contains(row.DefinitionId) == false).ToArray();
        foreach (var row in relevant.Where(row =>
                     row.SubjectType == FlowStartScopeSubject.Everyone ||
                     row.SubjectType == FlowStartScopeSubject.User && row.SubjectId == userId))
        {
            visible.Add(row.DefinitionId);
        }
        relevant = relevant.Where(row => visible.Contains(row.DefinitionId) == false).ToArray();
        if (relevant.Length == 0)
        {
            return ids.Where(visible.Contains).ToArray();
        }

        var roleIds = relevant.Any(row => row.SubjectType == FlowStartScopeSubject.Role)
            ? (await directory.GetUserRoleIdsAsync(userId, ct)).ToHashSet()
            : [];
        var deptIds = new HashSet<long>();
        if (relevant.Any(row => row.SubjectType == FlowStartScopeSubject.Dept))
        {
            var deptId = await directory.GetUserDeptIdAsync(userId, ct);
            if (deptId is { } currentDeptId)
            {
                var chain = await directory.GetDeptChainAsync(currentDeptId, ct);
                var enabled = await directory.GetEnabledDeptIdsAsync(chain, ct);
                deptIds.UnionWith(enabled);
            }
        }

        foreach (var row in relevant)
        {
            var matched = row.SubjectType switch
            {
                FlowStartScopeSubject.Everyone => true,
                FlowStartScopeSubject.Role => roleIds.Contains(row.SubjectId),
                FlowStartScopeSubject.Dept => deptIds.Contains(row.SubjectId),
                FlowStartScopeSubject.User => row.SubjectId == userId,
                _ => false
            };
            if (matched)
            {
                visible.Add(row.DefinitionId);
            }
        }
        return ids.Where(visible.Contains).ToArray();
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
