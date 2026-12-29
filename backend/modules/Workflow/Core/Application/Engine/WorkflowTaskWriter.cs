using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Application.Observability;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 运行期写入协作者：待办/令牌/办理人行的构造与待办关闭（源 warm-flow 的 task 写入语义）。
/// 从 <c>WorkflowEngine</c> 抽出，供所有推进路径复用同一套"关闭待办 → 写历史 → 消费令牌"实现；
/// 调用方仍负责事务边界（默认事务由命令管道承载）。
/// </summary>
public sealed class WorkflowTaskWriter(
    IFlowEngineRepository runtime,
    TimeProvider timeProvider,
    ICurrentUser currentUser)
{
    /// <summary>按节点创建待办行；节点未单独配置表单绑定即沿用实例快照。</summary>
    public static FlowTask NewTask(FlowInstance instance, FlowNode node)
    {
        var instanceBinding = WorkflowFormBinding.FromStorage(instance.FormBinding);
        var binding = WorkflowFormBinding.ResolveForNode(node, instanceBinding);
        binding.EnsureMatchesInstance(instanceBinding);
        return new FlowTask
        {
            DefinitionId = instance.DefinitionId,
            InstanceId = instance.Id,
            NodeCode = node.NodeCode,
            NodeName = node.NodeName,
            NodeType = node.NodeType,
            FlowStatus = WorkflowTaskStatus.Pending,
            FormBinding = string.IsNullOrWhiteSpace(node.FormBinding) ? instance.FormBinding : binding.ToStorageJson()
        };
    }

    /// <summary>新建令牌（主键由插入 AOP 的雪花算法回填；时间按业务时钟写入）。</summary>
    public FlowToken NewToken(FlowInstance instance, FlowNode node, string? branchKey, long? parentTokenId,
        string? status = null)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        return new FlowToken
        {
            InstanceId = instance.Id,
            NodeCode = node.NodeCode,
            NodeType = node.NodeType,
            NodeKind = ResolveTokenKind(node),
            Status = status ?? WorkflowTokenStatus.Active,
            ParentTokenId = parentTokenId,
            BranchKey = branchKey,
            CreateTime = now,
            UpdateTime = now
        };
    }

    /// <summary>令牌的节点种类：事件捕获 / 结构节点 / 审批类（沿用 node.ext 的 NodeKindEnum）。</summary>
    public static string ResolveTokenKind(FlowNode node)
    {
        if (WorkflowNodeEventConfig.Parse(node) is { IsCatchEvent: true })
        {
            return WorkflowTokenKind.Event;
        }
        if (node.NodeType == WorkflowNodeType.Start)
        {
            return WorkflowTokenKind.Start;
        }
        if (node.NodeType == WorkflowNodeType.End)
        {
            return WorkflowTokenKind.End;
        }
        if (WorkflowPath.IsGateway(node.NodeType))
        {
            return WorkflowTokenKind.Gateway;
        }
        return WorkflowNodeKindConfig.Parse(node).Kind;
    }

    /// <summary>待办所属令牌（引擎新建的待办必定有令牌；历史遗留的空值按无分支谱系处理）。</summary>
    public async Task<FlowToken?> GetTokenAsync(FlowTask task, CancellationToken ct)
        => task.TokenId is { } tokenId ? await runtime.GetTokenAsync(tokenId, ct) : null;

    /// <summary>构造待办办理人行。</summary>
    public static FlowTaskUser NewUser(long taskId, long userId)
        => new() { Type = WorkflowUserType.Approver, UserId = userId, TaskId = taskId };

    /// <summary>
    /// 条件关闭待办并仅对实际关闭的任务留痕；人工办理要求全部关闭，自动路径至少关闭一条才继续推进。
    /// </summary>
    /// <returns>是否有待办被本次调用关闭。</returns>
    public async Task<bool> CloseAsync(IReadOnlyList<FlowTask> tasks, string skipType, string taskStatus,
        FlowNode? targetNode, string approver, string? message, string? variable, CancellationToken ct,
        string? ext = null, bool requireAllClosed = false, string tokenStatus = WorkflowTokenStatus.Completed)
    {
        if (tasks.Count == 0)
        {
            return !requireAllClosed;
        }

        var closed = new List<FlowTask>(tasks.Count);
        foreach (var task in tasks)
        {
            if (await runtime.CloseTaskAsync(task.Id, ct))
            {
                closed.Add(task);
            }
            else if (requireAllClosed)
            {
                throw new DomainException(WorkflowMessages.TaskAlreadyDone);
            }
        }
        if (closed.Count == 0)
        {
            return false;
        }

        WorkflowTelemetry.RecordTasksCompleted(closed.Count,
            taskStatus == WorkflowTaskStatus.AutoPass ? closed.Count : 0);
        var taskIds = closed.Select(task => task.Id).ToArray();
        await runtime.DeleteTaskUsersAsync(taskIds, ct);

        // 待办关闭后挂载其上的边界事件不再生效（已触发的当前行随后由调用方置 DEAD）
        await runtime.CancelBoundaryWaitsAsync(taskIds, ct);

        var hisTasks = closed.Select(task => new FlowHisTask
        {
            DefinitionId = task.DefinitionId,
            InstanceId = task.InstanceId,
            TaskId = task.Id,
            NodeCode = task.NodeCode,
            NodeName = task.NodeName,
            NodeType = task.NodeType,
            TargetNodeCode = targetNode?.NodeCode,
            TargetNodeName = targetNode?.NodeName,
            Approver = approver,
            CooperateType = "none",
            SkipType = skipType,
            FlowStatus = taskStatus,
            FormBinding = task.FormBinding,
            ApproverSnapshot = task.ApproverSnapshot,
            Message = message,
            Variable = variable,
            Ext = ext,
            CreateTime = task.CreateTime,
            UpdateTime = timeProvider.GetUtcNow().UtcDateTime
        }).ToList();
        await runtime.AddHisTasksAsync(hisTasks, ct);

        // 令牌随待办一同消费：完成/取消由关闭语义决定，未完成的多分支作用域由调用方另行取消
        foreach (var tokenId in closed.Where(task => task.TokenId is not null)
                     .Select(task => task.TokenId!.Value).Distinct())
        {
            var token = await runtime.GetTokenAsync(tokenId, ct);
            if (token is null || token.Status is WorkflowTokenStatus.Completed or WorkflowTokenStatus.Cancelled)
            {
                continue;
            }
            token.Status = tokenStatus;
            token.JoinGroup = null;
            if (!await runtime.UpdateTokenAsync(token, ct))
            {
                throw new ConcurrencyConflictException("流程令牌已被其他操作消费，请刷新后重试");
            }
        }
        return true;
    }

    /// <summary>将剩余待办置为失效/终止（源 handUndoneTask / oneVoteVeto）。</summary>
    public async Task InvalidateRemainingAsync(long instanceId, string taskStatus, CancellationToken ct,
        long? exceptTaskId = null)
    {
        var remaining = (await runtime.GetTasksAsync(instanceId, ct))
            .Where(task => task.Id != exceptTaskId)
            .ToList();
        if (remaining.Count == 0)
        {
            return;
        }

        var approver = currentUser.UserId?.ToString(CultureInfo.CurrentCulture) ?? string.Empty;
        await CloseAsync(remaining, WorkflowSkipType.None, taskStatus, null, approver, null, null, ct,
            tokenStatus: WorkflowTokenStatus.Cancelled);
    }

    /// <summary>待办当前持办人（审批、转办、委派三类拥有办理权）。</summary>
    public async Task<long[]> GetTodoUserIdsAsync(long taskId, CancellationToken ct)
        => (await runtime.GetTaskUsersAsync([taskId], ct))
            .Where(user => user.Type is WorkflowUserType.Approver or WorkflowUserType.Transfer
                or WorkflowUserType.Delegate)
            .Select(user => user.UserId)
            .Where(id => id > 0)
            .Distinct()
            .ToArray();

    /// <summary>同步待办办理人快照：当前持办人 + 顺签队列中尚未轮到的办理人。</summary>
    public async Task SyncApproverSnapshotAsync(FlowTask task, CancellationToken ct)
    {
        var active = await GetTodoUserIdsAsync(task.Id, ct);
        var owners = active.Concat(WorkflowTaskSequence.Parse(task.PendingHandlers)
                .Where(id => !active.Contains(id)))
            .Distinct()
            .ToList();
        task.ApproverSnapshot = WorkflowTaskSequence.Serialize(owners);
        await runtime.UpdateTaskAsync(task, ct);
    }
}
