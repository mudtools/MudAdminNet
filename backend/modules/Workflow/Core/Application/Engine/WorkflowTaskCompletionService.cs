using MudAdmin.Modules.Workflow.Application.Completion;
using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Application.Observability;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;
using System.Globalization;

namespace MudAdmin.Modules.Workflow.Application.Engine;

/// <summary>
/// 办理门面（源 warm-flow <c>TaskService.skip</c> / <c>backProcess</c>）：办理与驳回。
/// <para>
/// 只负责办理前置链、短路与编排：委派回退/顺签/会签票签交 <see cref="WorkflowTaskVotingService"/>，
/// 短路通过后的关闭、分支、派发与通知交 <see cref="WorkflowCompletionOutcomeWriter"/>。
/// </para>
/// </summary>
public sealed class WorkflowTaskCompletionService(
    IFlowDefinitionRepository definitions,
    IFlowEngineRepository runtime,
    WorkflowTaskVotingService voting,
    WorkflowCompletionChain completionChain,
    WorkflowCompletionOutcomeWriter outcomeWriter,
    TimeProvider timeProvider)
{
    /// <summary>办理任务（源 TaskService.skip）：关闭当前待办 → 写历史 → 生成下一节点待办/结束流程。</summary>
    public async Task<bool> CompleteAsync(FlowCompleteBo bo, CancellationToken ct)
    {
        using var activity = WorkflowTelemetry.StartActivity("workflow.task.complete",
            bo.TaskId?.ToString(CultureInfo.InvariantCulture));
        try
        {
            return await CompleteCoreAsync(bo, ct);
        }
        catch (Exception ex)
        {
            WorkflowTelemetry.MarkFailed(activity, ex, ct);
            throw;
        }
    }

    private async Task<bool> CompleteCoreAsync(FlowCompleteBo bo, CancellationToken ct)
    {
        // 办理前置链路（docs/需求说明-01-系统基础设施.md：LiteFlow 办理链 → 显式责任链）：
        // 步骤 1 加载与权限校验、步骤 2 变量归一 + START 监听器；步骤 3（下一节点解析）
        // 必须在委派/会签短路判定之后执行，保持与源端 skip 的时序一致。
        var completion = new WorkflowCompletionContext(bo);
        await completionChain.ExecuteAsync(completion, ct, toOrder: 200);

        var task = completion.Task;
        var instance = completion.Instance;
        var userId = completion.UserId;
        var reject = completion.Reject;
        var variableJson = completion.VariableJson;

        // 办理人节点只允许提交：驳回/退回会把「只填单」变成跳过审批的旁路
        if (reject && WorkflowNodeKindConfig.Parse(completion.CurrentNode).IsRecipient)
        {
            throw new DomainException("办理人节点只能提交，不能退回或驳回");
        }

        if (!await runtime.TryReserveTaskAsync(task, ct))
        {
            throw new DomainException(WorkflowMessages.TaskAlreadyDone);
        }

        // 委派办理：受托人处理完成后回到委托人，流程不推进（源 TaskServiceImpl.handleDepute）
        if (await voting.TryHandleDeputeAsync(task, userId, bo.Message, ct))
        {
            instance.Variable = variableJson;
            await runtime.UpdateInstanceAsync(instance, ct);
            return true;
        }

        // 顺签：队列未空时只放行下一位，任务保持待办、流程不推进
        if (await voting.TryHandleSequenceAsync(task, userId, reject, bo, instance, completion.Definition, variableJson,
                ct))
        {
            instance.Variable = variableJson;
            await runtime.UpdateInstanceAsync(instance, ct);
            return true;
        }

        // 会签/票签：未达阈值时仅记录当前人并保留任务，不推进流程（源 TaskServiceImpl.cooperate）
        if (await voting.TryHandleCooperateAsync(task, userId, reject, bo.Message, variableJson, ct))
        {
            instance.Variable = variableJson;
            await runtime.UpdateInstanceAsync(instance, ct);
            return true;
        }

        // 步骤 3：下一节点解析 + 落点白名单校验 + 网关分支展开
        await completionChain.ExecuteAsync(completion, ct, fromOrder: 300);

        var outcome = new WorkflowCompletionOutcome(completion, task, instance, completion.Definition, completion.Nodes,
            completion.Skips, completion.CurrentNode, bo, reject, completion.SkipType, completion.VariableMap,
            variableJson, completion.ApplyNodeCode, userId);
        var result = await outcomeWriter.CompleteAsync(outcome, ct);
        if (result.Finished)
        {
            WorkflowTelemetry.RecordInstanceFinished(WorkflowStatus.Finish, instance.CreateTime,
                timeProvider.GetUtcNow().UtcDateTime);
        }
        return true;
    }

    /// <summary>
    /// 驳回（源 warm-flow backProcess）：默认退到申请人节点；显式指定 <paramref name="targetNodeCode"/> 时
    /// 由办理链按落点白名单校验（仅允许已办理过或图中的上游节点），避免借驳回向前跳审批。
    /// </summary>
    public async Task<bool> BackProcessAsync(long taskId, string? targetNodeCode, string? message, string? fileId,
        CancellationToken ct)
    {
        var task = await runtime.GetTaskAsync(taskId, ct)
                   ?? throw new DomainException("任务不存在或已办理!");
        var nodes = await definitions.GetNodesAsync(task.DefinitionId, ct);
        var skips = await definitions.GetSkipsAsync(task.DefinitionId, ct);
        var applyNodeCode = WorkflowPath.ResolveApplyNode(nodes, skips).NodeCode;
        if (string.Equals(applyNodeCode, task.NodeCode, StringComparison.Ordinal))
        {
            throw new DomainException("当前已是申请人节点，无法退回!");
        }

        return await CompleteAsync(new FlowCompleteBo
        {
            TaskId = taskId,
            SkipType = WorkflowSkipType.Reject,
            TargetNodeCode = string.IsNullOrWhiteSpace(targetNodeCode) ? applyNodeCode : targetNodeCode.Trim(),
            Message = message,
            FileId = fileId
        }, ct);
    }
}
