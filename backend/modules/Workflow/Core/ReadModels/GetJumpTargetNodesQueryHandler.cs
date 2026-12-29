using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.ReadModels;

/// <summary>强制跳转候选节点 Handler：当前定义的中间节点（排除待办所在节点），供干预弹窗选择落点</summary>
public sealed class GetJumpTargetNodesQueryHandler(
    IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope)
    : IQueryHandler<GetJumpTargetNodesQuery, IReadOnlyList<WorkflowNodeVo>>
{
    public async ValueTask<IReadOnlyList<WorkflowNodeVo>> Handle(GetJumpTargetNodesQuery query,
        CancellationToken cancellationToken)
    {
        var task = await WorkflowParticipantGuard.LoadVisibleTaskAsync(fsql, currentUser, dataScope, query.TaskId,
            cancellationToken);

        var nodes = await fsql.Select<FlowNode>()
            .Where(a => a.DefinitionId == task.DefinitionId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);

        return nodes
            .Where(node => node.NodeType == WorkflowNodeType.Between
                           && !string.Equals(node.NodeCode, task.NodeCode, StringComparison.Ordinal))
            .Select(GetNextNodeListQueryHandler.MapNode)
            .ToList();
    }
}
