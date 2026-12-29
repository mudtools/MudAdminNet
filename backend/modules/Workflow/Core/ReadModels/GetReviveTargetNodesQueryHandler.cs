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

/// <summary>复活候选节点 Handler：已结束实例所在定义的中间节点，供复活弹窗选择落点</summary>
public sealed class GetReviveTargetNodesQueryHandler(
    IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope)
    : IQueryHandler<GetReviveTargetNodesQuery, IReadOnlyList<WorkflowNodeVo>>
{
    public async ValueTask<IReadOnlyList<WorkflowNodeVo>> Handle(GetReviveTargetNodesQuery query,
        CancellationToken cancellationToken)
    {
        var instance = await WorkflowParticipantGuard.LoadVisibleAsync(fsql, currentUser, dataScope,
            query.InstanceId, "workflow:instance:list", WorkflowMessages.InstanceNotFound, cancellationToken);

        var nodes = await fsql.Select<FlowNode>()
            .Where(a => a.DefinitionId == instance.DefinitionId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);

        return nodes
            .Where(node => node.NodeType == WorkflowNodeType.Between)
            .Select(GetNextNodeListQueryHandler.MapNode)
            .ToList();
    }
}
