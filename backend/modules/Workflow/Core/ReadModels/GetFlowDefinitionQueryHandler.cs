using Microsoft.Extensions.Logging;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Infrastructure.Abstractions.ReadModels;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Observability;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>流程定义详情 Handler（源 GET /workflow/definition/{id}）</summary>
public sealed class GetFlowDefinitionQueryHandler(IFreeSql fsql, ILogger<GetFlowDefinitionQueryHandler> logger)
    : IQueryHandler<GetFlowDefinitionQuery, FlowDefinitionVo?>
{
    public async ValueTask<FlowDefinitionVo?> Handle(GetFlowDefinitionQuery query, CancellationToken cancellationToken)
    {
        var definition = await FlowDefinitionProjection.Alive(fsql)
            .Where(a => a.Id == query.Id)
            .FirstAsync(cancellationToken);
        if (definition is null)
        {
            return null;
        }
        var bindings = await FlowDefinitionProjection.LoadDefaultBindingsAsync(fsql, [definition.Id], logger,
            cancellationToken);
        return FlowDefinitionProjection.Map(definition, bindings.GetValueOrDefault(definition.Id));
    }
}
