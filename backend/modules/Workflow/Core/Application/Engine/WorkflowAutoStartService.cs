using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Application.Observability;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 自动发起状态机：事件等待行（定时启动/消息启动）与触发器发起。
/// 负责等待行读取/推进/终结、定义重载、开始节点变量构建、在线表单准备与投影，落库交给 <see cref="WorkflowStartInstanceWriter"/>。
/// </summary>
public sealed class WorkflowAutoStartService(
    IFlowEngineRepository runtime,
    IFlowDefinitionRepository definitions,
    WorkflowDefinitionStartGuard definitionGuard,
    WorkflowStartInstanceWriter writer,
    WorkflowFormStartService formStarts,
    WorkflowTriggerInitiatorDirectory initiatorDirectory,
    ICurrentUser currentUser,
    TimeProvider timeProvider)
{
    /// <summary>
    /// 启动事件触发：按等待行定位开始节点 → 生成实例与申请节点待办 → 申请节点自动通过（AUTO_PASS）→ 按跳转线生成后续待办。
    /// <paramref name="advanceWait"/> 为 true 时由到期扫描/消息投递驱动：定时启动按触发策略推进或终结等待行，
    /// 消息启动订阅常驻（只累加触发次数、状态保持 WAITING）；为 false 时为运维手动补发，不读写等待行。
    /// 返回新建实例 id；扫描路径下定义/节点已不可用（等待行被置 DEAD）时返回 null。
    /// </summary>
    internal async Task<long?> TryStartFromWaitAsync(long eventWaitId, string? businessId,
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
                $"等待记录状态为[{wait.Status}]，只有待触发的记录可以补发!");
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
        var applyNode = WorkflowPath.ResolveApplyNode(nodes, skips);
        var preparation = await formStarts.PrepareAsync(definition, applyNode,
            inputVariables, operatorId, !advanceWait && currentUser.IsAdmin, ct);
        var plan = new WorkflowStartPlan(definition, nodes, skips, startNode, applyNode,
            WorkflowFormBinding.ResolveForStart(applyNode), preparation, operatorId, initiatorDeptId,
            preparation?.Variables ?? inputVariables, instanceBusinessId, null, null, sourceLabel);
        var instanceId = await writer.CreateAutoPassInstanceAsync(plan, ct);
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
    internal async Task<long> StartFromTriggerAsync(FlowDefinition definition, string businessId,
        IReadOnlyDictionary<string, object?>? variables, long initiatorId, string sourceLabel, CancellationToken ct)
    {
        using var activity = WorkflowTelemetry.StartActivity("workflow.instance.trigger_start", businessId);
        try
        {
            return await StartFromTriggerCoreAsync(definition, businessId, variables, initiatorId, sourceLabel, ct);
        }
        catch (Exception ex)
        {
            WorkflowTelemetry.MarkFailed(activity, ex, ct);
            throw;
        }
    }

    private async Task<long> StartFromTriggerCoreAsync(FlowDefinition definition, string businessId,
        IReadOnlyDictionary<string, object?>? variables, long initiatorId, string sourceLabel, CancellationToken ct)
    {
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
        var applyNode = WorkflowPath.ResolveApplyNode(nodes, skips);
        var inputVariables = BuildAutoStartVariables(startNode, variables, initiatorId, businessId, initiatorDeptId);
        var preparation = await formStarts.PrepareAsync(definition, applyNode,
            inputVariables, initiatorId, attachmentUserIsAdmin: false, ct: ct);
        var plan = new WorkflowStartPlan(definition, nodes, skips, startNode, applyNode,
            WorkflowFormBinding.ResolveForStart(applyNode), preparation, initiatorId, initiatorDeptId,
            preparation?.Variables ?? inputVariables, businessId, null, null, sourceLabel);
        var instanceId = await writer.CreateAutoPassInstanceAsync(plan, ct);
        if (preparation is not null)
        {
            await formStarts.ProjectAsync(definition, instanceId, businessId, preparation, ct);
        }
        return instanceId;
    }

    /// <summary>开始节点默认变量 → 调用方补发变量 → 引擎内置变量（顺序即覆盖顺序）。</summary>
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
}
