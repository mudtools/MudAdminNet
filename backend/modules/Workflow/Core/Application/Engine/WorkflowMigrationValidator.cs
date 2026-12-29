using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 实例版本迁移校验器：只读加载与判定，产出可执行的 <see cref="WorkflowMigrationPlan"/>。
/// 校验全部先于写入（命令事务保证失败回滚）：运行态、无顺签、无汇聚/事件/子流程等待、
/// 节点按同编码或显式映射存在且为审批/办理节点、目标在线表单与实例固化表单一致。
/// </summary>
public sealed class WorkflowMigrationValidator(
    IFlowDefinitionRepository definitions,
    IFlowEngineRepository runtime,
    IFlowFormDataRepository formData)
{
    public async Task<WorkflowMigrationPlan> BuildAsync(long instanceId, long targetDefinitionId,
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

        return new WorkflowMigrationPlan(instance, current, target, tasks, runningTokens, attachedWaits, mapped,
            targetNodes, targetDefaultBinding, formProjection, taskTargets, tokenTargets);
    }
}
