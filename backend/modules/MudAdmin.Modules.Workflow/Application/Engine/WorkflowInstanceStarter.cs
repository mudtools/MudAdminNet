using System.Globalization;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Observability;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 实例发起协作者：人工发起（业务表单 / 在线表单）、无人工申请人的发起（定时启动 / 消息启动 / 触发器）。
/// <para>
/// 三条入口共用同一个"落实例 + 申请节点待办 + 办理人权限 + 监听器两段"的骨架，
/// 区别只在于申请人是否人工（人工发起留给申请人待办；自动发起按 AUTO_PASS 留痕后立即推进）。
/// 子流程启动仍由引擎经 <see cref="IWorkflowSubProcessLauncher"/> 端口交给任务创建协作者触发，
/// 因此本类不依赖子流程能力。
/// </para>
/// </summary>
public sealed class WorkflowInstanceStarter(
    IFlowDefinitionRepository definitions,
    WorkflowDefinitionStartGuard definitionGuard,
    IFlowEngineRepository runtime,
    WorkflowTaskWriter taskWriter,
    WorkflowNextTaskPlanner planner,
    WorkflowAdvancementService advancement,
    WorkflowNotifier notifier,
    WorkflowListenerDispatcher listeners,
    WorkflowFormStartService formStarts,
    WorkflowTriggerInitiatorDirectory initiatorDirectory,
    IWorkflowStartAuthorizer startAuthorizer,
    ICurrentUser currentUser,
    TimeProvider timeProvider,
    IUnitOfWork unitOfWork)
{
    /// <summary>业务表单发起入口；在线表单必须先经过共享表单准备管线。</summary>
    public Task<long> StartAsync(FlowStartBo bo, CancellationToken ct)
        => InTransactionAsync(() => StartCoreAsync(bo, null, ct), ct);

    /// <summary>在线表单发起（变量已由准备管线归一化）。</summary>
    public Task<long> StartPreparedAsync(FlowStartBo bo, WorkflowFormStartPreparation preparation,
        CancellationToken ct)
        => InTransactionAsync(() => StartCoreAsync(bo, preparation, ct), ct);

    /// <summary>
    /// 启动事件触发（对应源 <c>InsService.startByTimer</c>，定时启动与消息启动共用）：按等待行定位开始节点 →
    /// 生成实例与申请节点待办 → 申请节点自动通过（AUTO_PASS，启动事件没有人工申请人）→ 按跳转线生成后续待办。
    /// <para>
    /// <paramref name="advanceWait"/> 为 true 时由到期扫描/消息投递驱动：定时启动按触发策略推进或终结等待行，
    /// 消息启动订阅常驻（只累加触发次数、状态保持 WAITING）；为 false 时为运维手动补发，不读写等待行，
    /// 定时任务的下次触发时间与消息订阅均不受影响（源端同为「补发不推进」语义）。
    /// </para>
    /// 返回新建实例 id；扫描路径下定义/节点已不可用（等待行被置 DEAD）时返回 null。
    /// </summary>
    public Task<long?> TryStartFromWaitAsync(long eventWaitId, string? businessId,
        IReadOnlyDictionary<string, object?>? extraVariables, bool advanceWait, CancellationToken ct)
        => InTransactionAsync(() => TryStartFromWaitCoreAsync(eventWaitId, businessId, extraVariables,
            advanceWait, ct), ct);

    private async Task<long?> TryStartFromWaitCoreAsync(long eventWaitId, string? businessId,
        IReadOnlyDictionary<string, object?>? extraVariables, bool advanceWait, CancellationToken ct)
    {
        var wait = await runtime.GetEventWaitAsync(eventWaitId, ct)
                   ?? throw new DomainException("事件等待记录不存在!");
        if (wait.EventType is not (WorkflowEventType.TimerStart or WorkflowEventType.MessageStart))
        {
            throw new DomainException($"只有启动类事件（定时启动/消息启动）支持触发，当前事件类型为 {wait.EventType}");
        }

        // 消息启动订阅常驻：只累加触发次数；定时启动触发后按策略推进或终结
        var isMessageStart = wait.EventType == WorkflowEventType.MessageStart;
        if (wait.Status is not (WorkflowEventWaitStatus.Waiting or WorkflowEventWaitStatus.Retry
            or WorkflowEventWaitStatus.Running))
        {
            if (advanceWait)
            {
                return null;
            }
            throw new DomainException(
                $"等待记录状态为[{WorkflowEventNames.StatusName(wait.Status)}]，只有待触发的记录可以补发!");
        }

        FlowDefinition definition;
        try
        {
            definition = wait.DefinitionId is { } definitionId
                ? await definitionGuard.EnsureAsync(definitionId, null, ct)
                : throw new DomainException(WorkflowMessages.DefinitionNotFound);
        }
        catch (DomainException ex)
        {
            if (!advanceWait)
            {
                throw;
            }
            wait.Status = WorkflowEventWaitStatus.Dead;
            wait.NextTriggerAt = null;
            wait.LastError = ex.Message;
            WorkflowEventWaitService.ClearEventLock(wait);
            await runtime.UpdateEventWaitAsync(wait, ct);
            return null;
        }

        var nodes = await definitions.GetNodesAsync(definition.Id, ct);
        var skips = await definitions.GetSkipsAsync(definition.Id, ct);
        var startNode = nodes.FirstOrDefault(node => node.NodeCode == wait.NodeCode
                                                     && node.NodeType == WorkflowNodeType.Start);
        if (startNode is null)
        {
            if (!advanceWait)
            {
                throw new DomainException($"事件节点【{wait.NodeCode}】不是开始节点，无法执行定时启动!");
            }
            wait.Status = WorkflowEventWaitStatus.Dead;
            wait.NextTriggerAt = null;
            wait.LastError = $"事件节点【{wait.NodeCode}】不是开始节点";
            WorkflowEventWaitService.ClearEventLock(wait);
            await runtime.UpdateEventWaitAsync(wait, ct);
            return null;
        }

        // 启动事件没有登录用户：手动补发取当前用户，扫描/消息投递回退到定义创建人（审核留痕与 ${initiator} 解析都需要）
        var operatorId = currentUser.UserId ?? definition.CreateBy ?? 0;
        if (operatorId <= 0)
        {
            throw new DomainException("启动事件缺少发起人：请手动补发，或为流程定义保留创建人");
        }
        var initiatorDeptId = await initiatorDirectory.GetDeptIdAsync(operatorId, ct);

        var plannedAt = wait.NextTriggerAt ?? timeProvider.GetUtcNow().UtcDateTime;
        var instanceBusinessId = string.IsNullOrWhiteSpace(businessId)
            ? isMessageStart
                ? $"M{wait.Id}_{plannedAt:yyyyMMddHHmmssfff}"
                : $"T{wait.Id}_{plannedAt:yyyyMMddHHmmss}"
            : businessId.Trim();

        var sourceLabel = $"{(isMessageStart ? "消息启动" : "定时启动")}[{wait.NodeCode}]";
        var inputVariables = BuildAutoStartVariables(startNode, extraVariables, operatorId, instanceBusinessId,
            initiatorDeptId);
        var preparation = await formStarts.PrepareAsync(definition, WorkflowPath.ResolveApplyNode(nodes, skips),
            inputVariables, operatorId, !advanceWait && currentUser.IsAdmin, ct);
        var instanceId = await StartAutoPassInstanceAsync(definition, nodes, skips, instanceBusinessId,
            preparation?.Variables ?? inputVariables, operatorId, initiatorDeptId, sourceLabel, ct);
        if (preparation is not null)
        {
            await formStarts.ProjectAsync(definition, instanceId, instanceBusinessId, preparation, ct);
        }

        if (advanceWait)
        {
            wait.RepeatCount = (wait.RepeatCount ?? 0) + 1;
            wait.LastError = null;
            if (isMessageStart)
            {
                // 消息启动是常驻订阅：每次投递都新建实例，等待行保持待触发、无排期时间
                wait.NextTriggerAt = null;
                wait.Status = WorkflowEventWaitStatus.Waiting;
            }
            else
            {
                var next = wait.TriggerType is null
                    ? null
                    : WorkflowEventTriggers.ComputeFollowingTrigger(wait.TriggerType, wait.TriggerInterval ?? string.Empty,
                        plannedAt, wait.RepeatCount.Value, wait.MaxRepeatCount);
                wait.NextTriggerAt = next;
                wait.Status = next is null ? WorkflowEventWaitStatus.Dead : WorkflowEventWaitStatus.Waiting;
            }
            WorkflowEventWaitService.ClearEventLock(wait);
            await runtime.UpdateEventWaitAsync(wait, ct);
        }

        return instanceId;
    }

    /// <summary>
    /// 触发器发起（Webhook / 事件观察 / 定时触发共用）：外部触发没有登录申请人，
    /// 申请节点按 AUTO_PASS 留痕后直接流转到首个审批节点；发起人由触发器配置人（回退定义创建人）承担。
    /// </summary>
    public Task<long> StartFromTriggerAsync(FlowDefinition definition, string businessId,
        IReadOnlyDictionary<string, object?>? variables, long initiatorId, string sourceLabel, CancellationToken ct)
        => InTransactionAsync(() => StartFromTriggerCoreAsync(definition, businessId, variables,
            initiatorId, sourceLabel, ct), ct);

    private async Task<long> StartFromTriggerCoreAsync(FlowDefinition definition, string businessId,
        IReadOnlyDictionary<string, object?>? variables, long initiatorId, string sourceLabel, CancellationToken ct)
    {
        using var activity = WorkflowTelemetry.StartActivity("workflow.instance.trigger_start", businessId);
        if (string.IsNullOrWhiteSpace(businessId))
        {
            throw new DomainException("业务id不能为空");
        }
        if (initiatorId <= 0)
        {
            throw new DomainException("触发器发起人无效，请检查触发器配置");
        }
        definition = await definitionGuard.EnsureAsync(definition.Id, null, ct);

        var nodes = await definitions.GetNodesAsync(definition.Id, ct);
        var skips = await definitions.GetSkipsAsync(definition.Id, ct);
        var initiatorDeptId = await initiatorDirectory.GetDeptIdAsync(initiatorId, ct);
        var startNode = nodes.FirstOrDefault(node => node.NodeType == WorkflowNodeType.Start)
                        ?? throw new DomainException(WorkflowMessages.LostStartNode);
        var inputVariables = BuildAutoStartVariables(startNode, variables, initiatorId, businessId, initiatorDeptId);
        var preparation = await formStarts.PrepareAsync(definition, WorkflowPath.ResolveApplyNode(nodes, skips),
            inputVariables, initiatorId, attachmentUserIsAdmin: false, ct: ct);
        var instanceId = await StartAutoPassInstanceAsync(definition, nodes, skips, businessId,
            preparation?.Variables ?? inputVariables, initiatorId, initiatorDeptId, sourceLabel, ct);
        if (preparation is not null)
        {
            await formStarts.ProjectAsync(definition, instanceId, businessId, preparation, ct);
        }
        return instanceId;
    }

    private async Task<T> InTransactionAsync<T>(Func<Task<T>> operation, CancellationToken ct)
    {
        if (unitOfWork.Depth > 0)
        {
            return await operation();
        }
        await unitOfWork.BeginAsync(ct);
        try
        {
            var result = await operation();
            await unitOfWork.CommitAsync(ct);
            return result;
        }
        catch
        {
            await unitOfWork.RollbackAsync(ct);
            throw;
        }
    }

    private async Task<long> StartCoreAsync(FlowStartBo bo, WorkflowFormStartPreparation? preparation,
        CancellationToken ct)
    {
        using var activity = WorkflowTelemetry.StartActivity("workflow.instance.start", bo.BusinessId);
        if (string.IsNullOrWhiteSpace(bo.BusinessId))
        {
            throw new DomainException("业务id不能为空");
        }

        var definition = await ResolveDefinitionAsync(bo, ct);
        await startAuthorizer.EnsureCanStartAsync(definition.Id, ct);

        // 同一业务单据不允许并行存在多个未结束实例（撤回/作废/终止/完成后可重新发起）
        var existing = await runtime.GetInstanceByBusinessIdAsync(bo.BusinessId!, ct);
        if (existing is not null
            && existing.FlowStatus is not (WorkflowStatus.Finish or WorkflowStatus.Invalid
                or WorkflowStatus.Termination or WorkflowStatus.Cancel))
        {
            throw new DomainException("该业务已存在进行中的流程实例，请勿重复发起!");
        }

        var nodes = await definitions.GetNodesAsync(definition.Id, ct);
        var skips = await definitions.GetSkipsAsync(definition.Id, ct);
        WorkflowFormBinding.EnsureDefinitionOnlineForm(nodes, skips);
        var applyNode = WorkflowPath.ResolveApplyNode(nodes, skips);
        var binding = WorkflowFormBinding.ResolveForStart(applyNode);
        if (binding.IsOnline)
        {
            if (preparation is null
                || preparation.Form.Id != binding.FormId
                || preparation.Version.Id != binding.FormVersionId
                || preparation.Version.FormId != binding.FormId
                || preparation.Version.IsPublish is not (FlowFormVersionRecord.Published or FlowFormVersionRecord.Invalid))
            {
                throw new DomainException("在线表单流程必须通过在线表单发起接口提交");
            }
        }
        var startNode = nodes.FirstOrDefault(node => node.NodeType == WorkflowNodeType.Start)
                        ?? throw new DomainException(WorkflowMessages.LostStartNode);
        var initiatorId = currentUser.UserId ?? throw new NotLoginException();

        // 在线表单只采用准备管线归一化后的变量；业务表单沿用调用方变量。
        var variables = WorkflowVariables.CopyMap(preparation?.Variables ?? bo.Variables);
        WorkflowVariables.SetBuiltIn(variables, WorkflowConstants.Initiator, initiatorId);
        WorkflowVariables.SetBuiltIn(variables, WorkflowConstants.BusinessId, bo.BusinessId);
        if (currentUser.DeptId is { } deptId)
        {
            WorkflowVariables.SetBuiltIn(variables, WorkflowConstants.InitiatorDeptId, deptId);
        }
        else
        {
            variables.Remove(WorkflowConstants.InitiatorDeptId);
        }

        // 开始监听器：源 InsServiceImpl.start 在算下一节点之前执行，此时实例尚未创建
        await listeners.NotifyAsync(WorkflowListenerTypes.Start, new WorkflowListenerContext
        {
            Definition = definition,
            Node = startNode,
            Variables = variables,
            Approvers = new Dictionary<long, List<long>>(),
            ApplyNodeCode = applyNode.NodeCode,
            Handler = initiatorId.ToString(CultureInfo.CurrentCulture),
            SkipType = WorkflowSkipType.Pass
        }, ct);

        var instance = new FlowInstance
        {
            DefinitionId = definition.Id,
            DefinitionVersion = definition.Version,
            BusinessId = bo.BusinessId!,
            BusinessCode = bo.BusinessCode,
            BusinessTitle = bo.BusinessTitle,
            NodeType = applyNode.NodeType,
            NodeCode = applyNode.NodeCode,
            NodeName = applyNode.NodeName,
            Variable = WorkflowVariables.Serialize(variables),
            FlowStatus = WorkflowStatus.Waiting,
            ActivityStatus = WorkflowActivityStatus.Active,
            FormBinding = binding.ToStorageJson(),
            // 发起人显式落库：撤销/挂起/作废的权限判定与 ${initiator} 回退都依赖它
            CreateBy = initiatorId
        };
        await runtime.AddInstanceAsync(instance, ct);

        var token = taskWriter.NewToken(instance, applyNode, null, null);
        await runtime.AddTokensAsync([token], ct);
        var task = WorkflowTaskWriter.NewTask(instance, applyNode);
        task.TokenId = token.Id;
        task.ApproverSnapshot = initiatorId.ToString(CultureInfo.InvariantCulture);
        await runtime.AddTasksAsync([task], ct);
        await runtime.AddTaskUsersAsync([WorkflowTaskWriter.NewUser(task.Id, initiatorId)], ct);
        await planner.AddWaitsForTaskAsync(nodes, applyNode, instance, task.Id, ct);

        // 分派 → 落实办理人 → 创建（源 InsServiceImpl.start 的 assignment/endCreateListener 两段）
        var startPlan = new NextTaskPlan();
        startPlan.Tasks.Add(task);
        startPlan.Approvers[task.Id] = [initiatorId];
        var desiredApprovers = new Dictionary<long, List<long>>(startPlan.Approvers);
        var context = new WorkflowListenerContext
        {
            Definition = definition,
            Instance = instance,
            Node = startNode,
            NextNodes = [applyNode],
            NextTasks = [task],
            Variables = variables,
            Approvers = desiredApprovers,
            ApplyNodeCode = applyNode.NodeCode,
            Handler = initiatorId.ToString(CultureInfo.CurrentCulture),
            SkipType = WorkflowSkipType.Pass
        };
        await listeners.NotifyAsync(WorkflowListenerTypes.Assignment, context, ct);
        await planner.ApplyApproverOverridesAsync(startPlan, desiredApprovers, ct);
        await planner.DispatchCreateAsync(definition, instance, [applyNode], [task], variables, applyNode.NodeCode,
            initiatorId.ToString(CultureInfo.CurrentCulture), null, WorkflowSkipType.Pass, ct);

        instance.Variable = WorkflowVariables.Serialize(variables);
        await runtime.UpdateInstanceAsync(instance, ct);

        await notifier.NotifyBusinessStatusAsync(instance, ct);
        WorkflowTelemetry.RecordInstanceStarted();
        return instance.Id;
    }

    private async Task<FlowDefinition> ResolveDefinitionAsync(FlowStartBo bo, CancellationToken ct)
    {
        if (bo.DefinitionId is { } definitionId)
        {
            return await definitionGuard.EnsureAsync(definitionId, bo.ExpectedRevision, ct);
        }
        if (string.IsNullOrWhiteSpace(bo.FlowCode))
        {
            throw new DomainException("流程编码与流程定义id不能同时为空");
        }
        return await definitionGuard.EnsureByFlowCodeAsync(bo.FlowCode!, bo.ExpectedRevision, ct);
    }

    private static Dictionary<string, object?> BuildAutoStartVariables(FlowNode startNode,
        IReadOnlyDictionary<string, object?>? extraVariables, long operatorId, string businessId, long? initiatorDeptId)
    {
        var variables = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in WorkflowNodeEventConfig.ReadVariables(startNode.Ext))
        {
            variables[item.Key] = item.Value;
        }
        if (extraVariables is not null)
        {
            foreach (var item in extraVariables)
            {
                variables[item.Key] = item.Value;
            }
        }
        WorkflowVariables.SetBuiltIn(variables, WorkflowConstants.Initiator, operatorId);
        WorkflowVariables.SetBuiltIn(variables, WorkflowConstants.BusinessId, businessId);
        if (initiatorDeptId is { } deptId)
        {
            WorkflowVariables.SetBuiltIn(variables, WorkflowConstants.InitiatorDeptId, deptId);
        }
        else
        {
            variables.Remove(WorkflowConstants.InitiatorDeptId);
        }
        return variables;
    }

    /// <summary>
    /// 无人工申请人的发起核心（定时/消息启动与触发器共用）：
    /// 业务号查重 → 实例 + 申请节点待办 + 办理人 → 申请节点 AUTO_PASS → 按跳转线生成后续待办。
    /// </summary>
    private async Task<long> StartAutoPassInstanceAsync(FlowDefinition definition, IReadOnlyList<FlowNode> nodes,
        IReadOnlyList<FlowSkip> skips, string instanceBusinessId, IReadOnlyDictionary<string, object?>? extraVariables,
        long operatorId, long? initiatorDeptId, string sourceLabel, CancellationToken ct)
    {
        WorkflowFormBinding.EnsureDefinitionOnlineForm(nodes, skips);
        var existing = await runtime.GetInstanceByBusinessIdAsync(instanceBusinessId, ct);
        if (existing is not null
            && existing.FlowStatus is not (WorkflowStatus.Finish or WorkflowStatus.Invalid
                or WorkflowStatus.Termination or WorkflowStatus.Cancel))
        {
            throw new DomainException($"业务【{instanceBusinessId}】已存在进行中的流程实例，请勿重复启动!");
        }

        var startNode = nodes.FirstOrDefault(node => node.NodeType == WorkflowNodeType.Start)
                        ?? throw new DomainException(WorkflowMessages.LostStartNode);

        // 变量顺序：开始节点默认变量 → 调用方补发变量 → 引擎内置变量
        var variables = BuildAutoStartVariables(startNode, extraVariables, operatorId, instanceBusinessId,
            initiatorDeptId);

        await listeners.NotifyAsync(WorkflowListenerTypes.Start, new WorkflowListenerContext
        {
            Definition = definition,
            Node = startNode,
            Variables = variables,
            Approvers = new Dictionary<long, List<long>>(),
            ApplyNodeCode = WorkflowPath.ResolveApplyNode(nodes, skips).NodeCode,
            Handler = operatorId.ToString(CultureInfo.CurrentCulture),
            SkipType = WorkflowSkipType.Pass
        }, ct);

        var applyNode = WorkflowPath.ResolveApplyNode(nodes, skips);
        var variableJson = WorkflowVariables.Serialize(variables);
        var instance = new FlowInstance
        {
            DefinitionId = definition.Id,
            DefinitionVersion = definition.Version,
            BusinessId = instanceBusinessId,
            BusinessCode = WorkflowVariables.ReadString(variableJson, "businessCode"),
            BusinessTitle = WorkflowVariables.ReadString(variableJson, "businessTitle"),
            NodeType = applyNode.NodeType,
            NodeCode = applyNode.NodeCode,
            NodeName = applyNode.NodeName,
            Variable = variableJson,
            FlowStatus = WorkflowStatus.Waiting,
            ActivityStatus = WorkflowActivityStatus.Active,
            FormBinding = WorkflowFormBinding.ResolveForStart(applyNode).ToStorageJson(),
            CreateBy = operatorId
        };
        await runtime.AddInstanceAsync(instance, ct);

        var applyToken = taskWriter.NewToken(instance, applyNode, null, null);
        await runtime.AddTokensAsync([applyToken], ct);
        var applyTask = WorkflowTaskWriter.NewTask(instance, applyNode);
        applyTask.TokenId = applyToken.Id;
        applyTask.ApproverSnapshot = operatorId.ToString(CultureInfo.InvariantCulture);
        await runtime.AddTasksAsync([applyTask], ct);
        await runtime.AddTaskUsersAsync([WorkflowTaskWriter.NewUser(applyTask.Id, operatorId)], ct);

        // 申请节点自动通过：无人工申请人，按源 TaskStatus.AUTO_PASS 留痕后继续流转
        await taskWriter.CloseAsync([applyTask], WorkflowSkipType.Pass, WorkflowTaskStatus.AutoPass, null, "system",
            $"{sourceLabel}自动通过申请节点", instance.Variable, ct);
        await advancement.AdvanceAfterAutoPassAsync(instance, definition, nodes, skips, applyTask, ct);

        await notifier.NotifyBusinessStatusAsync(instance, ct);
        WorkflowTelemetry.RecordInstanceStarted();
        return instance.Id;
    }
}
