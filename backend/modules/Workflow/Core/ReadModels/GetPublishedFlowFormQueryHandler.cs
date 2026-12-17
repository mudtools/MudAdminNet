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

/// <summary>已发布表单 Handler（设计器/选择场景；内容取当前发布版本，不受草稿影响）</summary>
public sealed class GetPublishedFlowFormQueryHandler(IFlowFormRepository forms)
    : IQueryHandler<GetPublishedFlowFormQuery, IReadOnlyList<FlowFormVo>>
{
    public async ValueTask<IReadOnlyList<FlowFormVo>> Handle(GetPublishedFlowFormQuery query,
        CancellationToken cancellationToken)
    {
        var published = await forms.GetPublishedAsync(cancellationToken);
        var list = new List<FlowFormVo>(published.Count);
        foreach (var form in published)
        {
            var version = await forms.GetCurrentVersionAsync(form, cancellationToken);
            list.Add(DesignerDefaults.MapForm(form, version));
        }
        return list;
    }
}
