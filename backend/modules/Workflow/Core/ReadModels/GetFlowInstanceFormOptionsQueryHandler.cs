using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>
/// 实例列表「表单」筛选选项 Handler：扫描实例默认绑定快照中的在线表单，
/// 去重后按表单名称排序；选项值与分页 FormPath 筛选同口径。
/// </summary>
public sealed class GetFlowInstanceFormOptionsQueryHandler(
    IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope)
    : IQueryHandler<GetFlowInstanceFormOptionsQuery, IReadOnlyList<FlowFormOptionVo>>
{
    public async ValueTask<IReadOnlyList<FlowFormOptionVo>> Handle(GetFlowInstanceFormOptionsQuery query,
        CancellationToken cancellationToken)
    {
        var select = await WorkflowParticipantGuard.ScopeAsync(fsql, currentUser, dataScope,
            "workflow:instance:list", cancellationToken);
        var formIds = (await select
                .Where(fi => fi.FormBinding != null)
                .Distinct()
                .ToListAsync(fi => fi.FormBinding, cancellationToken))
            .Select(WorkflowFormBinding.FromStorage)
            .Where(binding => binding.IsOnline)
            .Select(binding => binding.FormId!.Value)
            .Distinct()
            .ToArray();
        if (formIds.Length == 0)
        {
            return [];
        }

        return (await fsql.Select<FlowForm>()
                .Where(form => formIds.Contains(form.Id))
                .ToListAsync(form => new { form.Id, form.FormName }, cancellationToken))
            .Where(form => !string.IsNullOrEmpty(form.FormName))
            .OrderBy(form => form.FormName, StringComparer.Ordinal)
            .Select(form => new FlowFormOptionVo
            {
                FormPath = form.Id.ToString(CultureInfo.InvariantCulture),
                FormName = form.FormName
            })
            .ToList();
    }
}
