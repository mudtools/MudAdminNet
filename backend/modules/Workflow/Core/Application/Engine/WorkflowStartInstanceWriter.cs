using System.Globalization;

using MudAdmin.Modules.Workflow.Application.Listeners;
using MudAdmin.Modules.Workflow.Application.Observability;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 发起落库协作者：人工发起与自动发起共用「实例 + 申请节点待办 + 办理人权限 + 监听器两段」骨架。
/// 只调用端口/仓储，不开启事务（事务由门面 <see cref="WorkflowInstanceStarter"/> 的 InTransactionAsync 承载）。
/// </summary>
public sealed class WorkflowStartInstanceWriter(
    IFlowEngineRepository runtime,
    WorkflowTaskWriter taskWriter,
    WorkflowNextTaskPlanner planner,
    WorkflowListenerDispatcher listeners,
    WorkflowAdvancementService advancement,
    WorkflowNotifier notifier)
{
    /// <summary>人工发起落库：开始监听器 → 实例/令牌/申请待办/办理人/等待行 → assignment 监听器 → 分派 → 通知与遥测。</summary>
    internal async Task<long> CreateApplicationInstanceAsync(WorkflowStartPlan plan, CancellationToken ct)
    {
        var definition = plan.Definition;
        var nodes = plan.Nodes;
        var startNode = plan.StartNode;
        var applyNode = plan.ApplyNode;
        var variables = plan.Variables;
        var initiatorId = plan.InitiatorId;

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
            BusinessId = plan.BusinessId,
            BusinessCode = plan.BusinessCode,
            BusinessTitle = plan.BusinessTitle,
            NodeType = applyNode.NodeType,
            NodeCode = applyNode.NodeCode,
            NodeName = applyNode.NodeName,
            Variable = WorkflowVariables.Serialize(variables),
            FlowStatus = WorkflowStatus.Waiting,
            ActivityStatus = WorkflowActivityStatus.Active,
            FormBinding = plan.Binding.ToStorageJson(),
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

    /// <summary>
    /// 无人工申请人的发起落库（定时/消息启动与触发器共用）：
    /// 业务号查重 → 开始监听器 → 实例 + 申请节点待办 + 办理人 → 申请节点 AUTO_PASS → 按跳转线生成后续待办。
    /// </summary>
    internal async Task<long> CreateAutoPassInstanceAsync(WorkflowStartPlan plan, CancellationToken ct)
    {
        WorkflowFormBinding.EnsureDefinitionOnlineForm(plan.Nodes, plan.Skips);
        var existing = await runtime.GetInstanceByBusinessIdAsync(plan.BusinessId, ct);
        if (existing is not null
            && existing.FlowStatus is not (WorkflowStatus.Finish or WorkflowStatus.Invalid
                or WorkflowStatus.Termination or WorkflowStatus.Cancel))
        {
            throw new DomainException($"业务【{plan.BusinessId}】已存在进行中的流程实例，请勿重复启动!");
        }

        var startNode = plan.Nodes.FirstOrDefault(node => node.NodeType == WorkflowNodeType.Start)
                        ?? throw new DomainException(WorkflowMessages.LostStartNode);

        var applyNode = WorkflowPath.ResolveApplyNode(plan.Nodes, plan.Skips);
        var variables = plan.Variables;

        await listeners.NotifyAsync(WorkflowListenerTypes.Start, new WorkflowListenerContext
        {
            Definition = plan.Definition,
            Node = startNode,
            Variables = variables,
            Approvers = new Dictionary<long, List<long>>(),
            ApplyNodeCode = applyNode.NodeCode,
            Handler = plan.InitiatorId.ToString(CultureInfo.CurrentCulture),
            SkipType = WorkflowSkipType.Pass
        }, ct);

        // 监听器可改写变量（如自动发起标记），必须在监听器之后再序列化
        var variableJson = WorkflowVariables.Serialize(variables);
        var instance = new FlowInstance
        {
            DefinitionId = plan.Definition.Id,
            DefinitionVersion = plan.Definition.Version,
            BusinessId = plan.BusinessId,
            BusinessCode = WorkflowVariables.ReadString(variableJson, "businessCode"),
            BusinessTitle = WorkflowVariables.ReadString(variableJson, "businessTitle"),
            NodeType = applyNode.NodeType,
            NodeCode = applyNode.NodeCode,
            NodeName = applyNode.NodeName,
            Variable = variableJson,
            FlowStatus = WorkflowStatus.Waiting,
            ActivityStatus = WorkflowActivityStatus.Active,
            FormBinding = WorkflowFormBinding.ResolveForStart(applyNode).ToStorageJson(),
            CreateBy = plan.InitiatorId
        };
        await runtime.AddInstanceAsync(instance, ct);

        var applyToken = taskWriter.NewToken(instance, applyNode, null, null);
        await runtime.AddTokensAsync([applyToken], ct);
        var applyTask = WorkflowTaskWriter.NewTask(instance, applyNode);
        applyTask.TokenId = applyToken.Id;
        applyTask.ApproverSnapshot = plan.InitiatorId.ToString(CultureInfo.InvariantCulture);
        await runtime.AddTasksAsync([applyTask], ct);
        await runtime.AddTaskUsersAsync([WorkflowTaskWriter.NewUser(applyTask.Id, plan.InitiatorId)], ct);

        // 申请节点自动通过：无人工申请人，按源 TaskStatus.AUTO_PASS 留痕后继续流转
        await taskWriter.CloseAsync([applyTask], WorkflowSkipType.Pass, WorkflowTaskStatus.AutoPass, null, "system",
            $"{plan.SourceLabel}自动通过申请节点", instance.Variable, ct);
        await advancement.AdvanceAfterAutoPassAsync(instance, plan.Definition, plan.Nodes, plan.Skips, applyTask, ct);

        await notifier.NotifyBusinessStatusAsync(instance, ct);
        WorkflowTelemetry.RecordInstanceStarted();
        return instance.Id;
    }
}
