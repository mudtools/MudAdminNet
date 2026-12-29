using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Observability;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Application.Runtime;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 任务创建协作者（源 <c>TaskServiceImpl.addTask</c> + <c>userService.taskAddUsers</c>）：
/// 给定"下一节点集合"生成待办/令牌/办理人权限/边界与超时等待行，并把监听器改写应用到刚落库的计划上。
/// <para>
/// 它是发起、办理、干预、子流程恢复四条路径的公共能力，因此先于干预服务抽出；
/// 子流程启动经 <see cref="IWorkflowSubProcessLauncher"/> 端口交给引擎，避免"创建 → 启动子流程 → 发起 → 创建"的构造函数环。
/// </para>
/// </summary>
public sealed partial class WorkflowNextTaskPlanner(
    IFlowEngineRepository runtime,
    WorkflowTaskWriter taskWriter,
    WorkflowAssigneeService assignees,
    IFlowDelegateRepository delegations,
    WorkflowListenerDispatcher listeners,
    IWorkflowSubProcessLauncher subProcesses,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    IOptions<DisplayOptions> displayOptions,
    ILogger<WorkflowNextTaskPlanner> logger)
{
    /// <summary>
    /// 生成下一节点待办：捕获事件节点只落等待行不派办理人；办理人解析失败先留空，留给分派监听器补齐；
    /// 顺签节点只把首位办理人落成待办权限，其余进 pending_handlers 队列依次放行。
    /// </summary>
    internal async Task<NextTaskPlan> CreateAsync(NextTaskContext context, List<FlowNode> betweenNodes,
        IReadOnlyList<FlowNode> allNodes, FlowHisTask? lastHis, bool reject, CancellationToken ct)
    {
        var instance = context.Instance;
        var definition = context.Definition;
        var branchKey = context.BranchKey;
        var splitNodeCode = context.SplitNodeCode;
        var parentTokenId = context.ParentTokenId;
        var plan = new NextTaskPlan();
        for (var index = 0; index < betweenNodes.Count; index++)
        {
            var node = betweenNodes[index];
            var nodeBranchKey = splitNodeCode is not null && betweenNodes.Count > 1
                ? WorkflowBranchKey.Combine(branchKey, splitNodeCode, index)
                : branchKey;

            // 子流程节点：不产生待办，令牌等待子实例完成（子实例结束 → 恢复父令牌并继续推进）
            if (WorkflowSubProcessConfig.Parse(node) is { } subConfig)
            {
                var subToken = taskWriter.NewToken(instance, node, nodeBranchKey, parentTokenId,
                    WorkflowTokenStatus.WaitingSub);
                await runtime.AddTokensAsync([subToken], ct);
                await subProcesses.LaunchAsync(instance, node, subConfig, subToken, context.Variables, ct);
                continue;
            }

            var newTask = WorkflowTaskWriter.NewTask(instance, node);
            // 每个待办一条令牌：分裂时打上分支谱系，捕获事件节点的令牌处于等待事件态
            var eventConfig = WorkflowNodeEventConfig.Parse(node);
            var newToken = taskWriter.NewToken(instance, node, nodeBranchKey, parentTokenId,
                eventConfig is { IsCatchEvent: true } ? WorkflowTokenStatus.WaitingEvent : null);
            await runtime.AddTokensAsync([newToken], ct);
            newTask.TokenId = newToken.Id;

            // 定时/消息捕获节点：不派办理人，落一条事件等待行（由扫描/消息投递唤醒）
            if (eventConfig is { IsCatchEvent: true })
            {
                await runtime.AddTasksAsync([newTask], ct);
                plan.Tasks.Add(newTask);
                await runtime.AddEventWaitAsync(eventConfig.ToWait(definition.Id, instance.Id, node.NodeCode,
                    newTask.Id, timeProvider.GetUtcNow().UtcDateTime,
                    defaultZone: displayOptions.Value.Resolve()), ct);
                plan.CatchEventTasks.Add(newTask.Id);
                continue;
            }

            var fallback = WorkflowApproverFallback.Parse(node);
            IReadOnlyList<long> approvers;
            try
            {
                approvers = await ResolveNextApproversAsync(node, instance, lastHis, reject, context.Variables, ct);
            }
            catch (DomainException) when (fallback.Mode == WorkflowFallbackMode.Static)
            {
                approvers = await TryResolveStaticFallbackAsync(fallback.Flag!, instance, context.Variables, ct);
            }
            catch (DomainException)
            {
                // 源端 permissionList 允许由分派监听器写入；此处留空，派发后仍为空再拒绝
                approvers = [];
            }

            // 候选池/挂起：允许生成无办理人待办，由用户认领或管理员改派接手
            var unassigned = approvers.Count == 0
                             && fallback.Mode is WorkflowFallbackMode.Candidate or WorkflowFallbackMode.Suspend;

            // 委托代理：有效期内把委托人收到的待办替换为代理人（退回原办理人不替换，避免回退错位）
            approvers = await ApplyDelegationAsync(approvers, definition, reject, ct);

            var sequence = WorkflowCooperate.IsSequence(node.NodeRatio);
            newTask.ApproverSnapshot = WorkflowTaskSequence.Serialize(approvers);
            if (sequence && approvers.Count > 1)
            {
                newTask.PendingHandlers = WorkflowTaskSequence.Serialize(approvers.Skip(1));
            }

            await runtime.AddTasksAsync([newTask], ct);
            plan.Tasks.Add(newTask);
            plan.Approvers[newTask.Id] = approvers.ToList();
            if (unassigned)
            {
                plan.UnassignedTasks.Add(newTask.Id);
            }
            if (sequence)
            {
                plan.SequenceTasks.Add(newTask.Id);
            }

            await runtime.AddTaskUsersAsync(sequence && approvers.Count > 1
                ? [WorkflowTaskWriter.NewUser(newTask.Id, approvers[0])]
                : approvers.Select(id => WorkflowTaskWriter.NewUser(newTask.Id, id)).ToList(), ct);

            // 边界事件：挂载在本节点上的定时/消息边界为这条待办登记等待行
            await AddBoundaryWaitsAsync(allNodes, node, instance, newTask.Id, ct);
            await AddTaskTimeoutWaitAsync(node, instance, newTask.Id, ct);
        }
        WorkflowTelemetry.RecordTasksCreated(plan.Tasks.Count);
        return plan;
    }

    /// <summary>
    /// 为待办登记边界事件等待行与任务超时等待行（建待办、拿回、迁移三处共用）。
    /// </summary>
    internal async Task AddWaitsForTaskAsync(IReadOnlyList<FlowNode> nodes, FlowNode node, FlowInstance instance,
        long taskId, CancellationToken ct)
    {
        await AddBoundaryWaitsAsync(nodes, node, instance, taskId, ct);
        await AddTaskTimeoutWaitAsync(node, instance, taskId, ct);
    }

    /// <summary>
    /// 按监听器改写后的办理人重建待办权限（仅在与计划不同时才落库）；
    /// 顺签待办改写后重新切分：首位进 flow_task_user，其余回 pending_handlers。
    /// </summary>
    internal async Task ApplyApproverOverridesAsync(NextTaskPlan plan, IDictionary<long, List<long>> desired,
        CancellationToken ct)
    {
        foreach (var (taskId, users) in desired)
        {
            if (plan.CatchEventTasks.Contains(taskId))
            {
                continue;
            }
            var origin = plan.Approvers.TryGetValue(taskId, out var value) ? value : null;
            if (!WorkflowListenerConfig.NeedsOverride(origin, users))
            {
                continue;
            }

            var task = plan.Tasks.First(item => item.Id == taskId);
            var sequence = plan.SequenceTasks.Contains(taskId);
            task.ApproverSnapshot = WorkflowTaskSequence.Serialize(users);
            task.PendingHandlers = sequence && users.Count > 1
                ? WorkflowTaskSequence.Serialize(users.Skip(1))
                : null;
            await runtime.UpdateTaskAsync(task, ct);

            await runtime.DeleteTaskUsersAsync([taskId], ct);
            await runtime.AddTaskUsersAsync(sequence
                ? [WorkflowTaskWriter.NewUser(taskId, users[0])]
                : users.Select(id => WorkflowTaskWriter.NewUser(taskId, id)).ToList(), ct);
            plan.Approvers[taskId] = users;
        }
    }

    /// <summary>干预类操作的目标节点白名单：必须是中间节点且能产生待办。</summary>
    internal static void EnsureApprovalTarget(FlowNode node, string action)
    {
        var kind = WorkflowNodeKindConfig.Parse(node);
        if (node.NodeType != WorkflowNodeType.Between
            || (!kind.IsApproval && !kind.IsRecipient)
            || WorkflowSubProcessConfig.Parse(node) is not null
            || WorkflowNodeEventConfig.Parse(node) is { IsCatchEvent: true })
        {
            throw new DomainException($"{action}目标节点不是可产生待办的审批/办理节点");
        }
    }

    /// <summary>落库前校验：普通待办必须有办理人（源端节点未配置办理人时的失败语义）</summary>
    internal static void EnsureApprovers(NextTaskPlan plan)
    {
        foreach (var task in plan.Tasks)
        {
            if (plan.CatchEventTasks.Contains(task.Id) || plan.UnassignedTasks.Contains(task.Id))
            {
                continue;
            }
            if (plan.Approvers.GetValueOrDefault(task.Id) is { Count: > 0 })
            {
                continue;
            }
            throw new DomainException($"节点【{task.NodeName ?? task.NodeCode}】未配置办理人，无法流转!");
        }
    }

    /// <summary>逐节点派发创建监听器（源 <c>ListenerUtil.endCreateListener</c>：node/task 指向新节点）</summary>
    internal async Task DispatchCreateAsync(FlowDefinition definition, FlowInstance instance,
        IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowTask> tasks, IDictionary<string, object?> variables,
        string? applyNodeCode, string handler, string? message, string? skipType, CancellationToken ct)
    {
        foreach (var nextTask in tasks)
        {
            var context = new WorkflowListenerContext
            {
                Definition = definition,
                Instance = instance,
                Node = nodes.FirstOrDefault(node => node.NodeCode == nextTask.NodeCode),
                Task = nextTask,
                Variables = variables,
                Approvers = new Dictionary<long, List<long>>(),
                ApplyNodeCode = applyNodeCode,
                Handler = handler,
                Message = message,
                SkipType = skipType
            };
            await listeners.NotifyAsync(WorkflowListenerTypes.Create, context, ct);
        }
    }

    private async Task<IReadOnlyList<long>> ResolveNextApproversAsync(FlowNode nextNode, FlowInstance instance,
        FlowHisTask? lastHis, bool reject, IReadOnlyDictionary<string, object?>? variables, CancellationToken ct)
    {
        var initiatorId = instance.CreateBy ?? currentUser.UserId ?? throw new ServiceException("流程发起人缺失");

        // 退回：优先回到上一节点原办理人（源 taskBack 沿用历史审批人）
        if (reject && lastHis is not null && lastHis.NodeCode == nextNode.NodeCode
                   && !string.IsNullOrWhiteSpace(lastHis.Approver))
        {
            var originals = lastHis.Approver!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(text => long.TryParse(text, out var id) ? id : 0L)
                .Where(id => id > 0)
                .ToArray();
            if (originals.Length > 0)
            {
                return originals;
            }
        }

        return await assignees.ResolveAsync(nextNode.PermissionFlag, initiatorId, variables,
            WorkflowNodeEventConfig.AllowsSelfApproval(nextNode), ct);
    }

    /// <summary>
    /// 委托代理替换：把当前时刻生效的委托人替换为代理人（只替换一跳，不递归代理人的委托）。
    /// 退回原办理人不替换，避免「退回给申请人却落到代理人」的错位。
    /// </summary>
    private async Task<IReadOnlyList<long>> ApplyDelegationAsync(IReadOnlyList<long> approvers,
        FlowDefinition definition, bool reject, CancellationToken ct)
    {
        if (reject || approvers.Count == 0)
        {
            return approvers;
        }

        var categoryId = long.TryParse(definition.Category, out var parsed) ? parsed : (long?)null;
        var mappings = await delegations.GetActiveMappingsAsync(approvers, definition.Id, categoryId,
            timeProvider.GetUtcNow().UtcDateTime, ct);
        if (mappings.Count == 0)
        {
            return approvers;
        }

        var replaced = approvers.Select(userId => mappings.GetValueOrDefault(userId, userId)).Distinct().ToArray();
        Log.LogDelegationApplied(logger, definition.FlowCode, approvers.Count, replaced.Length);
        return replaced;
    }

    /// <summary>静态兜底：按 ext.ApproverFallback 的标识再解析一次；仍为空则留给落库前校验拒绝</summary>
    private async Task<IReadOnlyList<long>> TryResolveStaticFallbackAsync(string flag, FlowInstance instance,
        IReadOnlyDictionary<string, object?>? variables, CancellationToken ct)
    {
        var initiatorId = instance.CreateBy ?? currentUser.UserId ?? 0;
        try
        {
            return await assignees.ResolveAsync(flag, initiatorId, variables, ct);
        }
        catch (DomainException ex)
        {
            Log.LogFallbackResolveFailed(logger, ex, flag);
            return [];
        }
    }

    /// <summary>为新建待办登记边界事件等待行（<c>attached_to_node_code</c> 指向本节点）</summary>
    private async Task AddBoundaryWaitsAsync(IReadOnlyList<FlowNode> nodes, FlowNode node, FlowInstance instance,
        long taskId, CancellationToken ct)
    {
        foreach (var boundary in nodes.Where(item => item.AttachedToNodeCode == node.NodeCode))
        {
            if (WorkflowNodeEventConfig.Parse(boundary) is not { IsBoundaryEvent: true } config)
            {
                continue;
            }

            await runtime.AddEventWaitAsync(
                config.ToWait(instance.DefinitionId, instance.Id, boundary.NodeCode, taskId,
                    timeProvider.GetUtcNow().UtcDateTime, defaultZone: displayOptions.Value.Resolve()), ct);
        }
    }

    /// <summary>为新建待办登记任务超时等待行（节点 ext 配置 timeout 时启用：提前提醒行 + 最终超时行）</summary>
    private async Task AddTaskTimeoutWaitAsync(FlowNode node, FlowInstance instance, long taskId,
        CancellationToken ct)
    {
        foreach (var wait in WorkflowNodeTimeout.CreateWaits(node, instance.DefinitionId, instance.Id, taskId,
                     timeProvider.GetUtcNow().UtcDateTime))
        {
            await runtime.AddEventWaitAsync(wait, ct);
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "委托代理替换办理人：flowCode={FlowCode} 原 {OriginCount} 人，替换后 {FinalCount} 人")]
        public static partial void LogDelegationApplied(ILogger logger, string? flowCode, int originCount,
            int finalCount);

        [LoggerMessage(Level = LogLevel.Warning, Message = "静态兜底解析办理人失败：flag={Flag}")]
        public static partial void LogFallbackResolveFailed(ILogger logger, DomainException exception, string flag);
    }
}
