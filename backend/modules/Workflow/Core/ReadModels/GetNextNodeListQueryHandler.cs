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

/// <summary>
/// 下一节点 Handler（源 FlwTaskServiceImpl.getNextNodeList）：从当前任务节点按 PASS 跳转广度优先遍历，
/// 网关分支按条件求值（变量缺失/条件不满足的分支跳过，而非抛错），只回传中间节点供"选择下一审批人"。
/// </summary>
public sealed class GetNextNodeListQueryHandler(
    IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope)
    : IQueryHandler<GetNextNodeListQuery, IReadOnlyList<WorkflowNodeVo>>
{
    public async ValueTask<IReadOnlyList<WorkflowNodeVo>> Handle(GetNextNodeListQuery query, CancellationToken cancellationToken)
    {
        var task = await WorkflowParticipantGuard.LoadVisibleTaskAsync(fsql, currentUser, dataScope, query.TaskId,
            cancellationToken);

        var nodes = await fsql.Select<FlowNode>()
            .Where(a => a.DefinitionId == task.DefinitionId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);
        var skips = await fsql.Select<FlowSkip>()
            .Where(a => a.DefinitionId == task.DefinitionId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);

        var instance = await fsql.Select<FlowInstance>()
            .Where(a => a.Id == task.InstanceId && (a.DelFlag == null || a.DelFlag != "1"))
            .FirstAsync(cancellationToken);
        var variables = WorkflowVariables.ToMap(instance?.Variable);
        if (query.Variables is not null)
        {
            foreach (var (key, value) in query.Variables)
            {
                variables[key] = value;
            }
        }

        var result = new List<WorkflowNodeVo>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<FlowNode>();

        foreach (var node in ExpandFrom(nodes, skips, task.NodeCode, variables))
        {
            queue.Enqueue(node);
        }

        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            if (!visited.Add(node.NodeCode) || node.NodeType == WorkflowNodeType.End)
            {
                continue;
            }

            if (node.NodeType == WorkflowNodeType.Between)
            {
                result.Add(MapNode(node));
            }

            foreach (var next in ExpandFrom(nodes, skips, node.NodeCode, variables))
            {
                queue.Enqueue(next);
            }
        }

        return result;
    }

    private static IReadOnlyList<FlowNode> ExpandFrom(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips,
        string nodeCode, IReadOnlyDictionary<string, object?> variables)
    {
        try
        {
            var next = WorkflowPath.ResolveNextNode(nodes, skips, nodeCode, WorkflowSkipType.Pass, null);
            return WorkflowPath.ExpandGateway(nodes, skips, next, variables);
        }
        catch (DomainException)
        {
            // 源端同样在条件变量缺失时跳过该分支（NULL_CONDITION_VALUE / NULL_SKIP_TYPE）
            return [];
        }
    }

    internal static WorkflowNodeVo MapNode(FlowNode node)
    {
        var (formCustom, formPath) = FormBindingView.Of(node.FormBinding);
        return new WorkflowNodeVo
        {
            NodeCode = node.NodeCode,
            NodeName = node.NodeName,
            NodeType = node.NodeType,
            PermissionFlag = node.PermissionFlag,
            NodeRatio = node.NodeRatio,
            AnyNodeSkip = node.AnyNodeSkip,
            FormCustom = formCustom,
            FormPath = formPath,
            Ext = node.Ext
        };
    }
}
