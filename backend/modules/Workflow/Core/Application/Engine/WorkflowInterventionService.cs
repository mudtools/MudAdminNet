using System.Globalization;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 管理员干预协作者：强制跳转、复活已结束流程、实例版本迁移（源 warm-flow 的 jump / revive / migrate）。
/// <para>
/// 三个动作都依赖任务创建能力（<see cref="WorkflowNextTaskPlanner.CreateAsync"/> 与
/// <see cref="WorkflowNextTaskPlanner.DispatchCreateAsync"/>），因此在该能力抽出之后才落地；
/// 子流程级联终止经 <see cref="IWorkflowSubProcessLauncher"/> 端口交给引擎。
/// 写入顺序与事务边界不变：所有校验先于写入，失败由命令事务整体回滚。
/// </para>
/// </summary>
public sealed partial class WorkflowInterventionService(
    IFlowDefinitionRepository definitions,
    IFlowEngineRepository runtime,
    WorkflowTaskWriter taskWriter,
    WorkflowNextTaskPlanner planner,
    WorkflowNotifier notifier,
    IWorkflowSubProcessLauncher subProcesses,
    ICurrentUser currentUser,
    WorkflowMigrationValidator migrationValidator,
    WorkflowMigrationApplier migrationApplier,
    ILogger<WorkflowInterventionService> logger)
{
    /// <summary>
    /// 强制跳转（管理员干预）：跳过当前全部待办，直接落到指定中间节点重新生成待办。
    /// 白名单：目标必须是当前定义中的中间节点（Between），且不能等于待办所在节点；
    /// 当前待办以 JUMP 留痕失效，汇聚等待行一并作废，目标节点按 create 监听器重新派发。
    /// </summary>
    public async Task<bool> JumpAsync(long taskId, string targetNodeCode, string? message, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(targetNodeCode))
        {
            throw new DomainException("跳转目标节点不能为空");
        }

        var task = await runtime.GetTaskAsync(taskId, ct)
                   ?? throw new DomainException("任务不存在或已办理!");
        var instance = await runtime.GetInstanceAsync(task.InstanceId, ct)
                       ?? throw new DomainException(WorkflowMessages.InstanceNotFound);
        if (instance.FlowStatus is not (WorkflowStatus.Waiting or WorkflowStatus.Back))
        {
            throw new DomainException(WorkflowMessages.InstanceFinished);
        }
        if (instance.ActivityStatus == WorkflowActivityStatus.Suspended)
        {
            throw new DomainException("流程已挂起，请先激活后再跳转!");
        }

        var definition = await definitions.GetAsync(instance.DefinitionId, ct)
                         ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);
        var nodes = await definitions.GetNodesAsync(definition.Id, ct);
        var skips = await definitions.GetSkipsAsync(definition.Id, ct);
        var target = nodes.FirstOrDefault(item => item.NodeCode == targetNodeCode.Trim())
                     ?? throw new DomainException($"目标节点[{targetNodeCode}]不存在，流程定义可能已被修改");
        WorkflowNextTaskPlanner.EnsureApprovalTarget(target, "跳转");
        if (string.Equals(target.NodeCode, task.NodeCode, StringComparison.Ordinal))
        {
            throw new DomainException("目标节点与当前节点相同，无需跳转");
        }

        var operatorId = currentUser.UserId ?? throw new NotLoginException();
        var operatorText = operatorId.ToString(CultureInfo.CurrentCulture);

        // 1) 当前待办全部失效（JUMP 留痕；同步取消挂载其上的边界/超时等待行）
        var pending = await runtime.GetTasksAsync(instance.Id, ct);
        if (!await taskWriter.CloseAsync(pending, WorkflowSkipType.Jump, WorkflowTaskStatus.Jump, target,
                operatorText, message, instance.Variable, ct, requireAllClosed: true,
                tokenStatus: WorkflowTokenStatus.Cancelled))
        {
            throw new DomainException(WorkflowMessages.TaskAlreadyDone);
        }
        await runtime.CancelInstanceTokensAsync(instance.Id, ct);
        await subProcesses.TerminateChildrenAsync(instance.Id, "父流程强制跳转，子流程终止", ct);

        // 2) 目标节点重新生成待办（含事件节点等待行、审批人兜底、边界/超时等待行）
        var variables = WorkflowVariables.ToMap(instance.Variable);
        var applyNodeCode = WorkflowPath.ResolveApplyNode(nodes, skips).NodeCode;
        var plan = await planner.CreateAsync(new NextTaskContext(instance, definition, variables),
            [target], nodes, null, false, ct);
        WorkflowNextTaskPlanner.EnsureApprovers(plan);
        if (plan.Tasks.Count == 0)
        {
            throw new DomainException("跳转目标节点不会产生待办，请选择审批/办理节点");
        }

        instance.TransitionTo(WorkflowStatus.Waiting);
        instance.NodeType = target.NodeType;
        instance.NodeCode = target.NodeCode;
        instance.NodeName = target.NodeName;
        await runtime.UpdateInstanceAsync(instance, ct);

        var listenerTasks = plan.Tasks.Where(item => !plan.CatchEventTasks.Contains(item.Id)).ToList();
        if (listenerTasks.Count > 0)
        {
            await planner.DispatchCreateAsync(definition, instance, [target], listenerTasks, variables, applyNodeCode,
                operatorText, message, WorkflowSkipType.Jump, ct);
        }
        await notifier.NotifyBusinessStatusAsync(instance, ct);
        Log.LogJumped(logger, instance.Id, taskId, target.NodeCode);
        return true;
    }

    /// <summary>
    /// 复活已结束流程（finish/termination/invalid）：按指定节点或原节点重建待办，实例回到运行中。
    /// 缺失待办按 create 监听器重新派发，原历史轨迹保留。
    /// </summary>
    public async Task<bool> ReviveAsync(long instanceId, string? targetNodeCode, string? message,
        CancellationToken ct)
    {
        var instance = await runtime.GetInstanceAsync(instanceId, ct)
                       ?? throw new DomainException(WorkflowMessages.InstanceNotFound);
        if (instance.FlowStatus is not (WorkflowStatus.Finish or WorkflowStatus.Termination
            or WorkflowStatus.Invalid))
        {
            throw new DomainException("仅已结束的流程支持复活!");
        }

        var definition = await definitions.GetAsync(instance.DefinitionId, ct)
                         ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);
        var nodes = await definitions.GetNodesAsync(definition.Id, ct);
        var skips = await definitions.GetSkipsAsync(definition.Id, ct);
        var applyNodeCode = WorkflowPath.ResolveApplyNode(nodes, skips).NodeCode;

        var nodeCode = string.IsNullOrWhiteSpace(targetNodeCode) ? instance.NodeCode : targetNodeCode.Trim();
        var node = nodes.FirstOrDefault(item => item.NodeCode == nodeCode)
                   ?? nodes.FirstOrDefault(item => item.NodeCode == applyNodeCode)
                   ?? throw new DomainException("流程定义缺少可复活的审批节点，请检查流程定义");
        WorkflowNextTaskPlanner.EnsureApprovalTarget(node, "复活");

        // 已结束实例理论上无待办；异常残留一并失效，避免复活后出现双份待办
        var stale = await runtime.GetTasksAsync(instance.Id, ct);
        if (stale.Count > 0)
        {
            await taskWriter.CloseAsync(stale, WorkflowSkipType.None, WorkflowTaskStatus.Invalid, node, "system",
                "复活已结束流程，清理残留待办", instance.Variable, ct, tokenStatus: WorkflowTokenStatus.Cancelled);
        }
        await runtime.CancelInstanceTokensAsync(instance.Id, ct);

        var variables = WorkflowVariables.ToMap(instance.Variable);
        var plan = await planner.CreateAsync(new NextTaskContext(instance, definition, variables),
            [node], nodes, null, false, ct);
        WorkflowNextTaskPlanner.EnsureApprovers(plan);
        if (plan.Tasks.Count == 0)
        {
            throw new DomainException("复活目标节点不会产生待办，请选择审批/办理节点");
        }

        instance.TransitionTo(WorkflowStatus.Waiting);
        instance.SetActivityStatus(WorkflowActivityStatus.Active);
        instance.NodeType = node.NodeType;
        instance.NodeCode = node.NodeCode;
        instance.NodeName = node.NodeName;
        await runtime.UpdateInstanceAsync(instance, ct);

        var operatorText = currentUser.UserId?.ToString(CultureInfo.CurrentCulture) ?? "system";
        var listenerTasks = plan.Tasks.Where(item => !plan.CatchEventTasks.Contains(item.Id)).ToList();
        if (listenerTasks.Count > 0)
        {
            await planner.DispatchCreateAsync(definition, instance, [node], listenerTasks, variables, applyNodeCode,
                operatorText, message, WorkflowSkipType.None, ct);
        }
        await notifier.NotifyBusinessStatusAsync(instance, ct);
        Log.LogRevived(logger, instance.Id, node.NodeCode);
        return true;
    }

    /// <summary>
    /// 实例版本迁移（E16）：把在途待办从当前定义版本迁到同一流程编码的另一个已发布版本。
    /// 只负责编排：<see cref="WorkflowMigrationValidator"/> 完成加载与判定并产出执行计划，
    /// <see cref="WorkflowMigrationApplier"/> 按计划落库；校验全部先于写入，命令事务保证失败回滚。
    /// </summary>
    public async Task<bool> MigrateAsync(long instanceId, long targetDefinitionId,
        IReadOnlyDictionary<string, string>? nodeMapping, CancellationToken ct)
    {
        var plan = await migrationValidator.BuildAsync(instanceId, targetDefinitionId, nodeMapping, ct);
        await migrationApplier.ApplyAsync(plan, ct);
        Log.LogMigrated(logger, plan.Instance.Id, plan.Current.Version, plan.Target.Version, plan.Tasks.Count);
        return true;
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "流程强制跳转：instanceId={InstanceId} taskId={TaskId} target={TargetNode}")]
        public static partial void LogJumped(ILogger logger, long instanceId, long taskId, string targetNode);

        [LoggerMessage(Level = LogLevel.Information, Message = "已结束流程复活：instanceId={InstanceId} nodeCode={NodeCode}")]
        public static partial void LogRevived(ILogger logger, long instanceId, string nodeCode);

        [LoggerMessage(Level = LogLevel.Information, Message = "流程实例版本迁移：instanceId={InstanceId} fromVersion={FromVersion} toVersion={ToVersion} taskCount={TaskCount}")]
        public static partial void LogMigrated(ILogger logger, long instanceId, string? fromVersion, string? toVersion,
            int taskCount);
    }
}
