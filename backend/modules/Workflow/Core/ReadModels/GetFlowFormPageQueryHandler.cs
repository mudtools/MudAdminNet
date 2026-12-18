using System.Globalization;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>表单库分页 Handler：排序白名单由仓储层经 OrderByMapper 收敛，并批量回填工作版本与引用数</summary>
public sealed class GetFlowFormPageQueryHandler(IFlowFormRepository forms)
    : IQueryHandler<GetFlowFormPageQuery, PageResult<FlowFormVo>>
{
    public async ValueTask<PageResult<FlowFormVo>> Handle(GetFlowFormPageQuery query,
        CancellationToken cancellationToken)
    {
        var (total, rows) = await forms.GetPageAsync(query.Query, query.Page, cancellationToken);
        var ids = rows.Select(row => row.Id).ToList();
        var versionMap = await forms.GetWorkingVersionMapAsync(ids, cancellationToken);
        var counts = await forms.CountReferencesAsync(ids, cancellationToken);
        var list = rows.Select(row =>
        {
            var vo = DesignerDefaults.MapForm(row, versionMap.GetValueOrDefault(row.Id));
            vo.ReferenceCount = counts.GetValueOrDefault(row.Id);
            return vo;
        }).ToList();
        return PageResult.Build(list, total);
    }
}
