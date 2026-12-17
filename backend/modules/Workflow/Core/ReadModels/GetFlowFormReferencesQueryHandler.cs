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

/// <summary>表单引用清单 Handler（与删除/失效的 Has* 同口径）</summary>
public sealed class GetFlowFormReferencesQueryHandler(IFlowFormRepository forms)
    : IQueryHandler<GetFlowFormReferencesQuery, FlowFormReferencesVo>
{
    public async ValueTask<FlowFormReferencesVo> Handle(GetFlowFormReferencesQuery query,
        CancellationToken cancellationToken)
    {
        var info = await forms.GetReferencesAsync(query.Id, cancellationToken);
        return new FlowFormReferencesVo
        {
            HasPublishedReference = info.HasPublishedReference,
            HasInstanceReference = info.HasInstanceReference,
            InstanceCount = info.InstanceCount,
            Definitions = info.Definitions.Select(definition => new FlowFormReferenceDefinitionVo
            {
                DefinitionId = definition.DefinitionId,
                FlowCode = definition.FlowCode,
                FlowName = definition.FlowName,
                Version = definition.Version,
                IsPublish = definition.IsPublish,
                NodeCodes = definition.NodeCodes.ToList()
            }).ToList()
        };
    }
}
