using System.Globalization;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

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
    IFlowFormDataRepository formData,
    IWorkflowSubProcessLauncher subProcesses,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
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

        var operatorId = currentUser.UserId ?? throw new ServiceException("当前用户未登录");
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
        var plan = await planner.CreateAsync(instance, definition, [target], nodes, null, false, variables, ct);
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
        var plan = await planner.CreateAsync(instance, definition, [node], nodes, null, false, variables, ct);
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
    /// 仅允许运行态且无汇聚/事件/子流程等待、待办不在顺签队列中的实例；节点按同编码或显式映射改写，
    /// 校验全部先于写入，命令事务保证失败回滚，迁移后可继续办理并按目标版本的跳转推进。
    /// </summary>
    public async Task<bool> MigrateAsync(long instanceId, long targetDefinitionId,
        IReadOnlyDictionary<string, string>? nodeMapping, CancellationToken ct)
    {
        var instance = await runtime.GetInstanceAsync(instanceId, ct)
                       ?? throw new DomainException(WorkflowMessages.InstanceNotFound);
        if (instance.FlowStatus is not (WorkflowStatus.Waiting or WorkflowStatus.Back))
        {
            throw new DomainException("仅运行中或已退回的流程支持版本迁移");
        }

        var current = await definitions.GetAsync(instance.DefinitionId, ct)
                      ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);
        var target = await definitions.GetAsync(targetDefinitionId, ct)
                     ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);
        if (!string.Equals(current.FlowCode, target.FlowCode, StringComparison.Ordinal))
        {
            throw new DomainException("只能迁移到同一流程编码的版本");
        }
        if (target.Id == current.Id)
        {
            throw new DomainException("目标版本与当前版本相同，无需迁移");
        }
        if (target.IsPublish != WorkflowPublishStatus.Published)
        {
            throw new DomainException("目标版本未发布，不能迁移");
        }

        var tasks = await runtime.GetTasksAsync(instance.Id, ct);
        if (tasks.Count == 0)
        {
            throw new DomainException("当前没有可迁移的待办任务");
        }
        if (tasks.Any(task => !string.IsNullOrWhiteSpace(task.PendingHandlers)))
        {
            throw new DomainException("存在顺签队列中的待办，暂不支持版本迁移");
        }

        var tokens = await runtime.GetTokensAsync(instance.Id, ct);
        var runningTokens = tokens
            .Where(token => token.Status is not (WorkflowTokenStatus.Completed or WorkflowTokenStatus.Cancelled))
            .ToList();
        var taskTokenIds = tasks.Where(task => task.TokenId is > 0)
            .Select(task => task.TokenId!.Value)
            .ToHashSet();
        if (runningTokens.Count == 0
            || runningTokens.Any(token => token.Status != WorkflowTokenStatus.Active
                                          || !taskTokenIds.Contains(token.Id)))
        {
            throw new DomainException("流程存在汇聚、事件、子流程或未关联待办的执行令牌，暂不支持版本迁移");
        }

        var targetNodes = await definitions.GetNodesAsync(target.Id, ct);
        var targetSkips = await definitions.GetSkipsAsync(target.Id, ct);
        WorkflowFormBinding.EnsureDefinitionOnlineForm(targetNodes, targetSkips);
        var targetDefaultBinding = WorkflowFormBinding.ResolveForStart(
            WorkflowPath.ResolveApplyNode(targetNodes, targetSkips));
        var taskIds = tasks.Select(task => task.Id).ToHashSet();
        var attachedWaits = (await runtime.GetEventWaitsByInstanceAsync(instance.Id, ct))
            .Where(wait => wait.AttachedTaskId is { } taskId && taskIds.Contains(taskId))
            .ToList();
        if (attachedWaits.Any(wait => wait.Status == WorkflowEventWaitStatus.Running))
        {
            throw new DomainException("待办边界或超时事件正在执行，暂不支持版本迁移");
        }

        var mapped = new Dictionary<string, FlowNode>(StringComparer.Ordinal);
        foreach (var task in tasks)
        {
            if (mapped.ContainsKey(task.NodeCode))
            {
                continue;
            }

            var targetCode = nodeMapping is not null && nodeMapping.TryGetValue(task.NodeCode, out var mappingValue)
                ? mappingValue?.Trim()
                : task.NodeCode;
            if (string.IsNullOrWhiteSpace(targetCode))
            {
                throw new DomainException($"节点【{task.NodeName ?? task.NodeCode}】未指定迁移目标");
            }

            var targetNode = targetNodes.FirstOrDefault(node =>
                                 string.Equals(node.NodeCode, targetCode, StringComparison.Ordinal))
                             ?? throw new DomainException(
                                 $"节点【{task.NodeName ?? task.NodeCode}】在目标版本中不存在，请补充节点映射");
            if (targetNode.NodeType != WorkflowNodeType.Between)
            {
                throw new DomainException(
                    $"节点【{targetNode.NodeName ?? targetNode.NodeCode}】不是审批/办理节点，不能作为迁移落点");
            }
            var kind = WorkflowNodeKindConfig.Parse(targetNode);
            if ((!kind.IsApproval && !kind.IsRecipient)
                || WorkflowSubProcessConfig.Parse(targetNode) is not null
                || WorkflowNodeEventConfig.Parse(targetNode) is { IsCatchEvent: true })
            {
                throw new DomainException(
                    $"节点【{targetNode.NodeName ?? targetNode.NodeCode}】不是审批/办理节点，不能作为迁移落点");
            }
            if (mapped.Values.Any(existing => existing.NodeCode == targetNode.NodeCode))
            {
                throw new DomainException(
                    $"多个待办节点映射到了同一目标节点【{targetNode.NodeName ?? targetNode.NodeCode}】，请调整映射");
            }
            mapped[task.NodeCode] = targetNode;
        }

        var targetBindings = tasks
            .Select(task => WorkflowFormBinding.ResolveForNode(mapped[task.NodeCode], targetDefaultBinding))
            .Append(targetDefaultBinding)
            .ToList();
        if (targetBindings.Any(binding => binding.IsOnline && binding.FormId is null))
        {
            throw new DomainException("目标版本存在未指定在线表单的节点，不能迁移");
        }
        var targetOnlineFormIds = targetBindings
            .Where(binding => binding.IsOnline && binding.FormId is { })
            .Select(binding => binding.FormId!.Value)
            .Distinct()
            .ToList();
        FlowFormData? formProjection = null;
        if (targetOnlineFormIds.Count > 0)
        {
            formProjection = await formData.GetByInstanceAsync(instance.Id, ct);
            if (targetOnlineFormIds.Any(formId => formProjection?.FormId != formId))
            {
                throw new DomainException("目标版本在线表单与实例固化表单不一致，不支持在途切换表单");
            }
        }

        // 改写前先按令牌记录落点：任务节点编码随后会被改写，不能再用它反查映射
        var tokenTargets = runningTokens.ToDictionary(
            token => token.Id,
            token => mapped[tasks.First(task => task.TokenId == token.Id).NodeCode]);
        var taskTargets = tasks.ToDictionary(task => task.Id, task => mapped[task.NodeCode]);

        foreach (var task in tasks)
        {
            var targetNode = mapped[task.NodeCode];
            task.DefinitionId = target.Id;
            task.NodeCode = targetNode.NodeCode;
            task.NodeName = targetNode.NodeName;
            task.NodeType = targetNode.NodeType;
            task.FormBinding = WorkflowFormBinding.ResolveForNode(targetNode, targetDefaultBinding).ToStorageJson();
            await runtime.UpdateTaskAsync(task, ct);
        }

        instance.DefinitionId = target.Id;
        instance.DefinitionVersion = target.Version;
        instance.FormBinding = targetDefaultBinding.ToStorageJson();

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
            await planner.AddWaitsForTaskAsync(targetNodes, targetNode, instance, task.Id, ct);
        }

        foreach (var token in runningTokens)
        {
            var targetNode = tokenTargets[token.Id];
            token.NodeCode = targetNode.NodeCode;
            token.NodeType = targetNode.NodeType;
            token.NodeKind = WorkflowNodeKindConfig.Parse(targetNode).Kind;
            if (!await runtime.UpdateTokenAsync(token, ct))
            {
                throw new ServiceException("流程令牌状态已变化，请刷新后重试迁移");
            }
        }

        var currentNodeCode = mapped.TryGetValue(instance.NodeCode, out var mappedCurrent)
            ? mappedCurrent.NodeCode
            : tasks[0].NodeCode;
        var currentNode = targetNodes.First(node => node.NodeCode == currentNodeCode);
        instance.NodeCode = currentNode.NodeCode;
        instance.NodeName = currentNode.NodeName;
        instance.NodeType = currentNode.NodeType;
        await runtime.UpdateInstanceAsync(instance, ct);
        if (formProjection is not null)
        {
            formProjection.DefinitionId = target.Id;
            formProjection.BusinessId = instance.BusinessId;
            formProjection.BusinessTitle = instance.BusinessTitle;
            formProjection.Data = WorkflowVariables.SerializeFormData(instance.Variable);
            await formData.UpsertAsync(formProjection, ct);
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
            Message = $"实例版本从 {current.Version} 迁移到 {target.Version}",
            Variable = instance.Variable,
            CreateTime = task.CreateTime,
            UpdateTime = timeProvider.GetUtcNow().UtcDateTime
        }).ToList(), ct);
        await notifier.NotifyBusinessStatusAsync(instance, ct);

        Log.LogMigrated(logger, instance.Id, current.Version, target.Version, tasks.Count);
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
