using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Observability;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 事件等待协作者：定时/消息事件的触发与消费、挂起顺延、边界事件（中断/非中断）、任务超时派发。
/// <para>
/// 它是引擎里"外部信号进入流程"的唯一入口，依赖已抽出的任务写入、超时策略与流转推进三个协作者；
/// 子流程恢复经 <see cref="IWorkflowSubProcessLauncher"/> 端口回调，不反向依赖引擎。
/// 抢占与租约语义（<c>lock_owner</c>/<c>lock_until</c>）沿用扫描侧契约，本类只负责执行与落状态。
/// </para>
/// </summary>
public sealed partial class WorkflowEventWaitService(
    IFlowDefinitionRepository definitions,
    IFlowEngineRepository runtime,
    WorkflowTaskWriter taskWriter,
    WorkflowTimeoutPolicy timeouts,
    WorkflowAdvancementService advancement,
    WorkflowNextTaskPlanner planner,
    WorkflowNotifier notifier,
    WorkflowListenerDispatcher listeners,
    IWorkflowSpelBeanResolver spelBeans,
    IWorkflowSubProcessLauncher subProcesses,
    TimeProvider timeProvider,
    IOptions<DisplayOptions> displayOptions,
    ILogger<WorkflowEventWaitService> logger)
{
    /// <summary>
    /// 触发事件等待（定时到点或收到消息）：关闭等待任务（系统留痕）→ 按 PASS 跳转继续流转。
    /// 重复型定时事件按 FIXED 间隔推进下一次触发时间；其余触发后置 DEAD。
    /// </summary>
    public async Task<bool> FireAsync(long eventWaitId, string? payload, CancellationToken ct)
    {
        using var activity = WorkflowTelemetry.StartActivity("workflow.event.fire");
        var wait = await runtime.GetEventWaitAsync(eventWaitId, ct)
                   ?? throw new DomainException("事件等待记录不存在!");
        // RUNNING 表示已被扫描侧抢占（lock_owner 持有租约），同样允许执行
        if (wait.Status is not (WorkflowEventWaitStatus.Waiting or WorkflowEventWaitStatus.Running))
        {
            return false;
        }

        // 边界事件：挂载在待办上的定时/消息事件，触发后按是否中断处理附属待办并走边界分支
        if (wait.EventType is WorkflowEventType.TimerBoundary or WorkflowEventType.MessageBoundary)
        {
            return await FireBoundaryAsync(wait, payload, ct);
        }

        var instance = await runtime.GetInstanceAsync(wait.InstanceId ?? 0, ct)
                       ?? throw new DomainException(WorkflowMessages.InstanceNotFound);

        if (!WorkflowInstanceState.CanRun(instance.FlowStatus))
        {
            wait.Status = WorkflowEventWaitStatus.Dead;
            wait.LastError = "流程实例已结束，事件不再执行";
            ClearEventLock(wait);
            await runtime.UpdateEventWaitAsync(wait, ct);
            return false;
        }

        // 挂起期间不消费任何实例事件（定时/任务超时顺延，消息保持待触发）
        if (instance.ActivityStatus != WorkflowActivityStatus.Active)
        {
            return await DeferSuspendedAsync(wait, instance, ct);
        }

        var task = wait.AttachedTaskId is { } attached
            ? await runtime.GetTaskAsync(attached, ct)
            : null;
        if (task is null && !string.IsNullOrWhiteSpace(wait.NodeCode))
        {
            task = await runtime.GetTaskByNodeAsync(instance.Id, wait.NodeCode!, ct);
        }
        if (task is null)
        {
            wait.Status = WorkflowEventWaitStatus.Dead;
            wait.LastError = "等待任务已不存在";
            ClearEventLock(wait);
            await runtime.UpdateEventWaitAsync(wait, ct);
            return false;
        }

        var definition = await definitions.GetAsync(instance.DefinitionId, ct)
                         ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);
        var nodes = await definitions.GetNodesAsync(definition.Id, ct);
        var skips = await definitions.GetSkipsAsync(definition.Id, ct);

        // 任务超时：提前提醒行只发提醒不流转；最终行按节点 timeoutAction 处理（autoPass/transferTo/suspend）
        if (wait.EventType == WorkflowEventType.TimerTask)
        {
            return await FireTaskTimeoutAsync(wait, instance, task, definition, nodes, skips, payload, ct);
        }

        if (!await taskWriter.CloseAsync([task], WorkflowSkipType.Pass, WorkflowTaskStatus.AutoPass, null, "system",
                $"事件触发[{wait.EventType}]", instance.Variable, ct))
        {
            return false;
        }

        await advancement.AdvanceAfterAutoPassAsync(instance, definition, nodes, skips, task, ct);

        // 等待行一次性消耗：任务已关闭，后续重复触发无对应待办（重复型定时事件应在节点再次进入时重新建行）
        await ConsumeAsync(wait, payload, ct);

        await notifier.NotifyBusinessStatusAsync(instance, ct);
        return true;
    }

    /// <summary>
    /// 任务超时到点处理：REMIND 行仅提醒办理人；最终行交给 <see cref="WorkflowTimeoutPolicy"/> 判定
    /// （transferTo 转办/兜底、suspend 挂起，或返回"按自动通过推进"）。
    /// </summary>
    private async Task<bool> FireTaskTimeoutAsync(FlowEventWait wait, FlowInstance instance, FlowTask task,
        FlowDefinition definition, IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips, string? payload,
        CancellationToken ct)
    {
        var node = nodes.FirstOrDefault(item => item.NodeCode == task.NodeCode);
        if (node is null)
        {
            wait.Status = WorkflowEventWaitStatus.Dead;
            wait.LastError = $"超时节点[{task.NodeCode}]已不在流程定义中";
            ClearEventLock(wait);
            await runtime.UpdateEventWaitAsync(wait, ct);
            return false;
        }

        if (wait.TriggerType == WorkflowEventTriggerType.Remind)
        {
            await timeouts.RemindAsync(task, node, instance, ct);
            await ConsumeAsync(wait, payload, ct);
            return true;
        }

        if (await timeouts.ApplyAsync(task, instance, node, ct))
        {
            if (!await taskWriter.CloseAsync([task], WorkflowSkipType.Pass, WorkflowTaskStatus.AutoPass, null,
                    "system", $"任务超时自动通过[{node.NodeName}]", instance.Variable, ct))
            {
                return false;
            }
            await advancement.AdvanceAfterAutoPassAsync(instance, definition, nodes, skips, task, ct);
        }

        await ConsumeAsync(wait, payload, ct);
        await notifier.NotifyBusinessStatusAsync(instance, ct);
        return true;
    }

    /// <summary>
    /// 边界事件触发（BPMN boundary event，对应 flow_event_wait 的 TIMER_BOUNDARY/MESSAGE_BOUNDARY）：
    /// 按 <c>attached_to_node_code</c> 的附属待办定位 → 中断型关闭附属待办并按边界节点 PASS 跳转继续流转；
    /// 非中断型保留附属待办，并行开出边界分支。同任务上的其它边界等待行由 <see cref="WorkflowTaskWriter"/> 一并取消。
    /// </summary>
    private async Task<bool> FireBoundaryAsync(FlowEventWait wait, string? payload, CancellationToken ct)
    {
        var instance = await runtime.GetInstanceAsync(wait.InstanceId ?? 0, ct)
                       ?? throw new DomainException(WorkflowMessages.InstanceNotFound);
        if (!WorkflowInstanceState.CanRun(instance.FlowStatus))
        {
            wait.Status = WorkflowEventWaitStatus.Dead;
            wait.LastError = "流程实例已结束，边界事件不再执行";
            ClearEventLock(wait);
            await runtime.UpdateEventWaitAsync(wait, ct);
            return false;
        }
        if (instance.ActivityStatus != WorkflowActivityStatus.Active)
        {
            return await DeferSuspendedAsync(wait, instance, ct);
        }

        var task = wait.AttachedTaskId is { } attached ? await runtime.GetTaskAsync(attached, ct) : null;
        if (task is null)
        {
            wait.Status = WorkflowEventWaitStatus.Dead;
            wait.NextTriggerAt = null;
            wait.LastError = "边界事件附属待办已不存在";
            ClearEventLock(wait);
            await runtime.UpdateEventWaitAsync(wait, ct);
            return false;
        }

        var definition = await definitions.GetAsync(instance.DefinitionId, ct)
                         ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);
        var nodes = await definitions.GetNodesAsync(definition.Id, ct);
        var skips = await definitions.GetSkipsAsync(definition.Id, ct);
        var boundaryNode = nodes.FirstOrDefault(node => node.NodeCode == wait.NodeCode)
                           ?? throw new DomainException($"边界事件节点【{wait.NodeCode}】不存在");

        if (wait.EventType == WorkflowEventType.MessageBoundary && !string.IsNullOrWhiteSpace(payload))
        {
            wait.Payload = payload;
        }

        var variableMap = WorkflowVariables.ToMap(instance.Variable);
        var nextNode = WorkflowPath.ResolveNextNode(nodes, skips, boundaryNode.NodeCode, WorkflowSkipType.Pass, null);
        // 边界事件落点同样穿透抄送/自动化/规则集，避免把穿透节点当待办创建
        var nextNodes = (await advancement.ResolveBlockingNodesAsync(definition, instance, nodes, skips,
            WorkflowPath.ExpandGateway(nodes, skips, nextNode, variableMap, spelBeans).ToList(),
            variableMap, ct)).ToList();
        var betweenNodes = nextNodes.Where(node => node.NodeType == WorkflowNodeType.Between).ToList();
        var targetNode = nextNodes.FirstOrDefault() ?? nextNode;
        var eventLabel = WorkflowEventNames.EventTypeName(wait.EventType);
        var taskToken = await taskWriter.GetTokenAsync(task, ct);
        var interrupting = IsInterrupting(boundaryNode);

        if (interrupting
            && !await taskWriter.CloseAsync([task], WorkflowSkipType.Pass, WorkflowTaskStatus.AutoPass, targetNode,
                "system", $"边界事件[{eventLabel}]触发", instance.Variable, ct))
        {
            return false;
        }

        var plan = new NextTaskPlan();
        if (betweenNodes.Count == 0)
        {
            var remaining = await runtime.GetTasksAsync(instance.Id, ct);
            if (remaining.Count == 0)
            {
                var endNode = nextNodes.FirstOrDefault(node => node.NodeType == WorkflowNodeType.End) ?? nextNode;
                instance.TransitionTo(WorkflowStatus.Finish);
                instance.NodeType = endNode.NodeType;
                instance.NodeCode = endNode.NodeCode;
                instance.NodeName = endNode.NodeName;
                await taskWriter.InvalidateRemainingAsync(instance.Id, WorkflowTaskStatus.Invalid, ct);
                await runtime.CancelInstanceTokensAsync(instance.Id, ct);
            }
        }
        else
        {
            plan = await planner.CreateAsync(instance, definition, betweenNodes, nodes, lastHis: null, reject: false,
                variableMap, ct, parentTokenId: taskToken?.Id);
            instance.TransitionTo(WorkflowStatus.Waiting);
            instance.NodeType = betweenNodes[0].NodeType;
            instance.NodeCode = betweenNodes[0].NodeCode;
            instance.NodeName = betweenNodes[0].NodeName;
        }

        var applyNodeCode = WorkflowPath.ResolveApplyNode(nodes, skips).NodeCode;
        var desiredApprovers = new Dictionary<long, List<long>>(plan.Approvers);
        var context = new WorkflowListenerContext
        {
            Definition = definition,
            Instance = instance,
            Node = boundaryNode,
            Task = task,
            NextNodes = betweenNodes,
            NextTasks = plan.Tasks,
            Variables = variableMap,
            Approvers = desiredApprovers,
            ApplyNodeCode = applyNodeCode,
            Handler = "system",
            SkipType = WorkflowSkipType.Pass
        };
        await listeners.NotifyAsync(WorkflowListenerTypes.Assignment, context, ct);
        await planner.ApplyApproverOverridesAsync(plan, desiredApprovers, ct);
        WorkflowNextTaskPlanner.EnsureApprovers(plan);
        await listeners.NotifyAsync(WorkflowListenerTypes.Finish, context, ct);
        await planner.DispatchCreateAsync(definition, instance, betweenNodes, plan.Tasks, variableMap, applyNodeCode,
            "system", null, WorkflowSkipType.Pass, ct);

        instance.Variable = WorkflowVariables.Serialize(variableMap);
        await runtime.UpdateInstanceAsync(instance, ct);
        await subProcesses.ResumeParentAsync(instance, ct);

        wait.RepeatCount = (wait.RepeatCount ?? 0) + 1;
        wait.NextTriggerAt = null;
        wait.Status = WorkflowEventWaitStatus.Dead;
        ClearEventLock(wait);
        await runtime.UpdateEventWaitAsync(wait, ct);

        await notifier.NotifyBusinessStatusAsync(instance, ct);
        return true;
    }

    /// <summary>一次性等待行消耗：累加触发次数、清空下次触发时间并置 DEAD（保留抢占释放）</summary>
    private async Task ConsumeAsync(FlowEventWait wait, string? payload, CancellationToken ct)
    {
        wait.RepeatCount = (wait.RepeatCount ?? 0) + 1;
        if (!string.IsNullOrWhiteSpace(payload))
        {
            wait.Payload = payload;
        }
        wait.NextTriggerAt = null;
        wait.Status = WorkflowEventWaitStatus.Dead;
        ClearEventLock(wait);
        await runtime.UpdateEventWaitAsync(wait, ct);
    }

    /// <summary>
    /// 挂起期间的事件顺延：不流转、不消耗、不报错。
    /// 定时类顺延一小时（避免每轮扫描重复命中），消息类保持待触发等激活后再投递；锁字段一并释放。
    /// </summary>
    private async Task<bool> DeferSuspendedAsync(FlowEventWait wait, FlowInstance instance, CancellationToken ct)
    {
        wait.Status = WorkflowEventWaitStatus.Waiting;
        if (wait.EventType.StartsWith("TIMER", StringComparison.Ordinal))
        {
            wait.NextTriggerAt = timeProvider.GetUtcNow().UtcDateTime.AddHours(1);
        }
        ClearEventLock(wait);
        await runtime.UpdateEventWaitAsync(wait, ct);
        Log.LogEventDeferred(logger, instance.Id, wait.EventType, wait.NodeCode);
        return false;
    }

    /// <summary>
    /// 复活已死的等待行（对应源 ReviveEventCommand）：只处理 DEAD 行，重算排期并回到 WAITING。
    /// 定时类按触发策略从当前时间重算；消息类只恢复订阅（无触发时间）。
    /// </summary>
    public async Task<bool> ReviveEventAsync(long eventWaitId, CancellationToken ct)
    {
        var wait = await runtime.GetEventWaitAsync(eventWaitId, ct)
                   ?? throw new DomainException("事件等待记录不存在!");
        if (wait.Status != WorkflowEventWaitStatus.Dead)
        {
            throw new DomainException(
                $"只有已死(DEAD)的等待记录可以复活，当前状态为[{WorkflowEventNames.StatusName(wait.Status)}]");
        }

        if (wait.EventType is WorkflowEventType.TimerCatch or WorkflowEventType.TimerBoundary)
        {
            if (wait.AttachedTaskId is { } attachedTaskId && await runtime.GetTaskAsync(attachedTaskId, ct) is null)
            {
                throw new DomainException("等待任务已不存在，无法复活；请重新发起流程");
            }
            wait.NextTriggerAt = WorkflowEventTriggers.ComputeNextTrigger(wait.TriggerType, wait.TriggerInterval,
                timeProvider.GetUtcNow().UtcDateTime, wait.MaxRepeatCount, ResolveWaitZone(wait));
        }
        else if (wait.EventType is WorkflowEventType.TimerStart)
        {
            wait.NextTriggerAt = WorkflowEventTriggers.ComputeNextTrigger(wait.TriggerType, wait.TriggerInterval,
                timeProvider.GetUtcNow().UtcDateTime, wait.MaxRepeatCount, ResolveWaitZone(wait));
        }
        else
        {
            wait.NextTriggerAt = null;
        }

        wait.Status = WorkflowEventWaitStatus.Waiting;
        wait.RetryAt = null;
        wait.LastError = null;
        return await runtime.UpdateEventWaitAsync(wait, ct);
    }

    /// <summary>等待行时区：节点时区优先，未配置回退 Display:TimeZone（与创建时一致）</summary>
    private TimeZoneInfo? ResolveWaitZone(FlowEventWait wait)
        => WorkflowNodeEventConfig.ResolveZone(wait.Timezone, displayOptions.Value.Resolve());

    /// <summary>释放事件等待行的抢占租约字段（发起/复活路径也复用，保持租约字段清理口径唯一）</summary>
    internal static void ClearEventLock(FlowEventWait wait)
    {
        wait.LockOwner = null;
        wait.LockUntil = null;
    }

    /// <summary>边界事件是否中断（interrupting 为空默认中断，兼容 Y/N、true/false、1/0）</summary>
    private static bool IsInterrupting(FlowNode node)
    {
        var text = node.Interrupting?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }
        if (text.Equals("N", StringComparison.OrdinalIgnoreCase) || text == "0")
        {
            return false;
        }
        return !bool.TryParse(text, out var flag) || flag;
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "流程已挂起，事件顺延：instanceId={InstanceId} eventType={EventType} nodeCode={NodeCode}")]
        public static partial void LogEventDeferred(ILogger logger, long instanceId, string eventType, string? nodeCode);
    }
}
