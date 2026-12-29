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

/// <summary>
/// 流程定义 JSON Handler（源 exportJson / queryDesign）：定义 + 节点 + 跳转组装为 DefJson，
/// 导出时 isPublish 置空（源 exportJson 显式 setIsPublish(null)）。
/// </summary>
public sealed class GetFlowDefinitionJsonQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetFlowDefinitionJsonQuery, string>
{
    public async ValueTask<string> Handle(GetFlowDefinitionJsonQuery query, CancellationToken cancellationToken)
    {
        var definition = await FlowDefinitionProjection.Alive(fsql)
                             .Where(a => a.Id == query.Id)
                             .FirstAsync(cancellationToken)
                         ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);

        var nodes = await fsql.Select<FlowNode>()
            .Where(a => a.DefinitionId == definition.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);
        var skips = await fsql.Select<FlowSkip>()
            .Where(a => a.DefinitionId == definition.Id && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);

        var defJson = FlowDefinitionJson.FromEntities(definition, nodes, skips);
        defJson.IsPublish = null;
        return FlowDefinitionJson.Serialize(defJson);
    }
}
