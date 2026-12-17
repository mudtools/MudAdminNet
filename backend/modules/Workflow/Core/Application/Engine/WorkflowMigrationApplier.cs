using System.Globalization;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 实例版本迁移应用器：只按校验器产出的 <see cref="WorkflowMigrationPlan"/> 落库，不做二次判定。
/// 写入顺序与原实现一致：待办改写 → 实例定义版本 → 旧事件等待取消 → 重建边界/超时等待 →
/// 令牌改写 → 实例节点 → 表单投影 → 历史留痕 → 业务状态通知。
/// </summary>
public sealed partial class WorkflowMigrationApplier(
    IFlowEngineRepository runtime,
    WorkflowNextTaskPlanner planner,
    WorkflowNotifier notifier,
    IFlowFormDataRepository formData,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    ILogger<WorkflowMigrationApplier> logger)
{
    public async Task ApplyAsync(WorkflowMigrationPlan plan, CancellationToken ct)
    {
        var instance = plan.Instance;
        var target = plan.Target;
        var tasks = plan.Tasks;
        var runningTokens = plan.RunningTokens;
        var attachedWaits = plan.AttachedWaits;
        var taskTargets = plan.TaskTargets;

        foreach (var task in tasks)
        {
            var targetNode = plan.MappedNodes[task.NodeCode];
            task.DefinitionId = target.Id;
            task.NodeCode = targetNode.NodeCode;
            task.NodeName = targetNode.NodeName;
            task.NodeType = targetNode.NodeType;
            task.FormBinding = WorkflowFormBinding.ResolveForNode(targetNode, plan.DefaultBinding).ToStorageJson();
            await runtime.UpdateTaskAsync(task, ct);
        }

        instance.DefinitionId = target.Id;
        instance.DefinitionVersion = target.Version;
        instance.FormBinding = plan.DefaultBinding.ToStorageJson();

        foreach (var wait in attachedWaits.Where(wait => wait.Status is WorkflowEventWaitStatus.Waiting
                         or WorkflowEventWaitStatus.Retry))
        {
            wait.Status = WorkflowEventWaitStatus.Cancelled;
            wait.NextTriggerAt = null;
            wait.RetryAt = null;
            wait.LockOwner = null;
            wait.LockUntil = null;
            wait.LastError = "实例版本迁移，旧事件等待已取消";
            await runtime.UpdateEventWaitAsync(wait, ct);
        }

        foreach (var task in tasks)
        {
            var targetNode = taskTargets[task.Id];
            await planner.AddWaitsForTaskAsync(plan.TargetNodes, targetNode, instance, task.Id, ct);
        }

        foreach (var token in runningTokens)
        {
            var targetNode = plan.TokenTargets[token.Id];
            token.NodeCode = targetNode.NodeCode;
            token.NodeType = targetNode.NodeType;
            token.NodeKind = WorkflowNodeKindConfig.Parse(targetNode).Kind;
            if (!await runtime.UpdateTokenAsync(token, ct))
            {
                throw new ServiceException("流程令牌状态已变化，请刷新后重试迁移");
            }
        }

        var currentNodeCode = plan.MappedNodes.TryGetValue(instance.NodeCode, out var mappedCurrent)
            ? mappedCurrent.NodeCode
            : tasks[0].NodeCode;
        var currentNode = plan.TargetNodes.First(node => node.NodeCode == currentNodeCode);
        instance.NodeCode = currentNode.NodeCode;
        instance.NodeName = currentNode.NodeName;
        instance.NodeType = currentNode.NodeType;
        await runtime.UpdateInstanceAsync(instance, ct);
        if (plan.FormProjection is not null)
        {
            plan.FormProjection.DefinitionId = target.Id;
            plan.FormProjection.BusinessId = instance.BusinessId;
            plan.FormProjection.BusinessTitle = instance.BusinessTitle;
            plan.FormProjection.Data = WorkflowVariables.SerializeFormData(instance.Variable);
            await formData.UpsertAsync(plan.FormProjection, ct);
        }

        var operatorId = currentUser.UserId;
        await runtime.AddHisTasksAsync(tasks.Select(task => new FlowHisTask
        {
            DefinitionId = target.Id,
            InstanceId = instance.Id,
            TaskId = task.Id,
            NodeCode = taskTargets[task.Id].NodeCode,
            NodeName = taskTargets[task.Id].NodeName,
            NodeType = taskTargets[task.Id].NodeType,
            TargetNodeCode = taskTargets[task.Id].NodeCode,
            TargetNodeName = taskTargets[task.Id].NodeName,
            Approver = operatorId?.ToString(CultureInfo.CurrentCulture),
            CooperateType = "migrate",
            SkipType = WorkflowSkipType.None,
            FlowStatus = WorkflowTaskStatus.Approval,
            FormBinding = task.FormBinding,
            ApproverSnapshot = task.ApproverSnapshot,
            Message = $"实例版本从 {plan.Current.Version} 迁移到 {target.Version}",
            Variable = instance.Variable,
            CreateTime = task.CreateTime,
            UpdateTime = timeProvider.GetUtcNow().UtcDateTime
        }).ToList(), ct);
        await notifier.NotifyBusinessStatusAsync(instance, ct);

        Log.LogApplied(logger, instance.Id, plan.Current.Version, target.Version, tasks.Count);
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "流程实例版本迁移落库：instanceId={InstanceId} fromVersion={FromVersion} toVersion={ToVersion} taskCount={TaskCount}")]
        public static partial void LogApplied(ILogger logger, long instanceId, string? fromVersion, string? toVersion,
            int taskCount);
    }
}
