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

/// <summary>表单详情 Handler（返回表头 + 工作版本：草稿优先，其次当前发布版本）</summary>
public sealed class GetFlowFormQueryHandler(IFlowFormRepository forms)
    : IQueryHandler<GetFlowFormQuery, FlowFormVo?>
{
    public async ValueTask<FlowFormVo?> Handle(GetFlowFormQuery query, CancellationToken cancellationToken)
    {
        var form = await forms.GetAsync(query.Id, cancellationToken);
        if (form is null)
        {
            return null;
        }
        var version = await forms.GetWorkingVersionAsync(form.Id, cancellationToken);
        return DesignerDefaults.MapForm(form, version);
    }
}
