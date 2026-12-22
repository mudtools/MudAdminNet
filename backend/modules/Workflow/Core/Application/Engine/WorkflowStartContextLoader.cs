using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Observability;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 人工发起上下文加载与校验：解析定义、启动守卫、发起授权、重复进行中实例、节点与连线、
/// 在线表单绑定与准备结果校验、变量归一化，产出 <see cref="WorkflowStartPlan"/>。
/// 不写库、不发监听器/通知——那些属于写入器，保证「未通过校验就没有副作用」。
/// </summary>
public sealed class WorkflowStartContextLoader(
    IFlowDefinitionRepository definitions,
    WorkflowDefinitionStartGuard definitionGuard,
    IFlowEngineRepository runtime,
    IWorkflowStartAuthorizer startAuthorizer,
    ICurrentUser currentUser)
{
    /// <summary>加载人工发起计划（业务表单 preparation 为空；在线表单携带准备管线结果）。</summary>
    internal async Task<WorkflowStartPlan> LoadHumanStartPlanAsync(FlowStartBo bo,
        WorkflowFormStartPreparation? preparation, CancellationToken ct)
    {
        using var activity = WorkflowTelemetry.StartActivity("workflow.instance.start", bo.BusinessId);
        try
        {
            return await LoadHumanStartPlanCoreAsync(bo, preparation, ct);
        }
        catch (Exception ex)
        {
            WorkflowTelemetry.MarkFailed(activity, ex, ct);
            throw;
        }
    }

    private async Task<WorkflowStartPlan> LoadHumanStartPlanCoreAsync(FlowStartBo bo,
        WorkflowFormStartPreparation? preparation, CancellationToken ct)
    {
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

        return new WorkflowStartPlan(definition, nodes, skips, startNode, applyNode, binding, preparation,
            initiatorId, currentUser.DeptId, variables, bo.BusinessId, bo.BusinessCode, bo.BusinessTitle,
            string.Empty);
    }

    /// <summary>按定义 id 或流程编码解析定义，保留缺省 revision 与二者皆空的异常语义。</summary>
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
}
