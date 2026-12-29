using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>已发布且激活定义的发起绑定解析，列表与远程数据源授权共用同一口径。</summary>
public static class WorkflowStartableFormResolver
{
    public static async Task<IReadOnlyList<StartableFormCandidate>> GetAuthorizedAsync(IFreeSql fsql,
        IWorkflowStartAuthorizer startAuthorizer, CancellationToken ct)
    {
        var definitions = await fsql.Select<FlowDefinition>()
            .Where(a => a.IsPublish == WorkflowPublishStatus.Published
                        && a.ActivityStatus == WorkflowActivityStatus.Active
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderByDescending(a => a.UpdateTime)
            .ToListAsync(ct);
        if (definitions.Count == 0)
        {
            return [];
        }

        var definitionIds = definitions.Select(item => item.Id).ToArray();
        var nodes = await fsql.Select<FlowNode>()
            .Where(a => definitionIds.Contains(a.DefinitionId) && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(ct);
        var skips = await fsql.Select<FlowSkip>()
            .Where(a => definitionIds.Contains(a.DefinitionId) && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(ct);

        var candidates = new List<StartableFormCandidate>();
        foreach (var definition in definitions)
        {
            var (binding, permissions) = ResolveStartForm(
                nodes.Where(node => node.DefinitionId == definition.Id).ToList(),
                skips.Where(skip => skip.DefinitionId == definition.Id).ToList());
            if (binding.Kind != WorkflowFormBindingKind.None)
            {
                candidates.Add(new StartableFormCandidate(definition, binding, permissions));
            }
        }
        if (candidates.Count == 0)
        {
            return [];
        }

        var visible = (await startAuthorizer.GetVisibleDefinitionIdsAsync(
            candidates.Select(item => item.Definition.Id).ToArray(), ct)).ToHashSet();
        return candidates.Where(item => visible.Contains(item.Definition.Id)).ToList();
    }

    public static (WorkflowFormBinding Binding, Dictionary<string, string> Permissions) ResolveStartForm(
        List<FlowNode> nodes, IReadOnlyList<FlowSkip> skips)
    {
        var permissions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (nodes.Count == 0)
        {
            return (WorkflowFormBinding.None, permissions);
        }
        FlowNode applyNode;
        try
        {
            applyNode = WorkflowPath.ResolveApplyNode(nodes, skips);
        }
        catch (DomainException)
        {
            return (WorkflowFormBinding.None, permissions);
        }
        foreach (var (field, mode) in WorkflowFormFieldPermissionConfig.Parse(applyNode))
        {
            permissions[field] = mode;
        }
        return (WorkflowFormBinding.ResolveForStart(applyNode), permissions);
    }
}

public sealed record StartableFormCandidate(FlowDefinition Definition, WorkflowFormBinding Binding,
    Dictionary<string, string> Permissions);

/// <summary>远程表单数据源按当前用户可见发起表单收敛；管理权限保留完整登记清单。</summary>
public static class WorkflowRemoteOptionScope
{
    private static readonly string[] ManagementPermissions =
    [
        "workflow:form:list", "workflow:form:query", "workflow:form:data:list",
        "workflow:task:list", "workflow:task:edit"
    ];

    public static async Task<IReadOnlySet<string>?> GetAllowedSourceKeysAsync(IFreeSql fsql,
        IWorkflowStartAuthorizer startAuthorizer, ICurrentUser currentUser, CancellationToken ct)
    {
        var user = currentUser.LoginUser;
        if (currentUser.IsAdmin || (user is not null &&
                                    PermissionChecker.HasAnyPermission(user.MenuPermission, ManagementPermissions)))
        {
            return null;
        }

        var candidates = await WorkflowStartableFormResolver.GetAuthorizedAsync(fsql, startAuthorizer, ct);
        var formIds = candidates.Where(item => item.Binding.IsOnline)
            .Select(item => item.Binding.FormId!.Value).Distinct().ToArray();
        if (formIds.Length == 0)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        var forms = await fsql.Select<FlowForm>()
            .Where(a => formIds.Contains(a.Id)
                        && a.IsPublish == FlowForm.Published
                        && a.FormType == FlowForm.TypeInternal
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .ToListAsync(a => new { a.Id, a.CurrentVersionId }, ct);
        var versionIds = forms.Where(form => form.CurrentVersionId.HasValue)
            .Select(form => form.CurrentVersionId!.Value).Distinct().ToArray();
        if (versionIds.Length == 0)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        var versions = await fsql.Select<FlowFormVersionRecord>()
            .Where(a => versionIds.Contains(a.Id))
            .ToListAsync(a => new { a.FormId, a.FormContent }, ct);
        var allowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var version in versions)
        {
            foreach (var sourceKey in WorkflowFormRuleValidator.ExtractRemoteSourceKeys(version.FormContent))
            {
                allowed.Add(sourceKey);
            }
        }
        return allowed;
    }
}
