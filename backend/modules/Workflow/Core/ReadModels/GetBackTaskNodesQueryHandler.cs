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
/// 可退回节点 Handler（源 FlwTaskServiceImpl.getBackTaskNode）：
/// 固定驳回节点（any_node_skip）优先；受托人只能退回当前节点；否则沿 PASS 跳转反向遍历，
/// 取"历史任务办理过的中间节点"作为可退回目标，无历史时回退到直接前驱。
/// </summary>
public sealed class GetBackTaskNodesQueryHandler(
    IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope)
    : IQueryHandler<GetBackTaskNodesQuery, IReadOnlyList<WorkflowNodeVo>>
{
    public async ValueTask<IReadOnlyList<WorkflowNodeVo>> Handle(GetBackTaskNodesQuery query, CancellationToken cancellationToken)
    {
        var task = await WorkflowParticipantGuard.LoadVisibleTaskAsync(fsql, currentUser, dataScope, query.TaskId,
            cancellationToken);

        var nodes = await fsql.Select<FlowNode>()
            .Where(a => a.DefinitionId == task.DefinitionId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);
        var currentNode = nodes.FirstOrDefault(node => node.NodeCode == query.NowNodeCode)
                          ?? throw new DomainException($"节点【{query.NowNodeCode}】不存在！");

        if (!string.IsNullOrWhiteSpace(currentNode.AnyNodeSkip))
        {
            return nodes.Where(node => node.NodeCode == currentNode.AnyNodeSkip)
                .Select(GetNextNodeListQueryHandler.MapNode)
                .ToList();
        }

        var hasDepute = await fsql.Select<FlowTaskUser>()
            .Where(a => a.TaskId == task.Id
                        && a.Type == WorkflowUserType.Delegate
                        && (a.DelFlag == null || a.DelFlag != "1"))
            .AnyAsync(cancellationToken);
        if (hasDepute)
        {
            return [GetNextNodeListQueryHandler.MapNode(currentNode)];
        }

        var skips = await fsql.Select<FlowSkip>()
            .Where(a => a.DefinitionId == task.DefinitionId && (a.DelFlag == null || a.DelFlag != "1"))
            .OrderBy(a => a.Id)
            .ToListAsync(cancellationToken);
        // 只取"审批类"留痕：协作留痕（skip_type=NONE）与抄送留痕（flow_status=copy）不代表节点已办理
        var noneSkip = WorkflowSkipType.None;
        var copyStatus = WorkflowTaskStatus.Copy;
        var hisCodes = (await fsql.Select<FlowHisTask>()
                .Where(a => a.InstanceId == task.InstanceId
                            && a.NodeType == WorkflowNodeType.Between
                            && a.SkipType != null
                            && a.SkipType != noneSkip
                            && a.FlowStatus != copyStatus
                            && (a.DelFlag == null || a.DelFlag != "1"))
                .ToListAsync(cancellationToken))
            .Select(his => his.NodeCode ?? string.Empty)
            .ToHashSet(StringComparer.Ordinal);

        var result = new List<WorkflowNodeVo>();
        var visited = new HashSet<string>(StringComparer.Ordinal) { query.NowNodeCode };
        var queue = new Queue<string>();
        queue.Enqueue(query.NowNodeCode);

        while (queue.Count > 0)
        {
            var code = queue.Dequeue();
            foreach (var skip in skips.Where(item => item.NextNodeCode == code
                                                    && item.SkipType == WorkflowSkipType.Pass))
            {
                var previous = nodes.FirstOrDefault(node => node.NodeCode == skip.NowNodeCode);
                if (previous is null || !visited.Add(previous.NodeCode))
                {
                    continue;
                }

                if (previous.NodeType == WorkflowNodeType.Between && hisCodes.Contains(previous.NodeCode))
                {
                    result.Add(GetNextNodeListQueryHandler.MapNode(previous));
                }
                queue.Enqueue(previous.NodeCode);
            }
        }

        if (result.Count == 0)
        {
            var previous = WorkflowPath.ResolveBackNode(nodes, skips, query.NowNodeCode, null);
            if (previous is not null)
            {
                result.Add(GetNextNodeListQueryHandler.MapNode(previous));
            }
        }

        return result;
    }
}
