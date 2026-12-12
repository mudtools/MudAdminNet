using FluentValidation;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

// 办理写侧命令：统一委托 WorkflowEngine（事务由 ITransactionalCommand → 管道 Behavior 承载），
// Handler 只做参数兜底与转调，业务规则集中在引擎内，便于单测与后续扩展（委派/转办/加减签）。

/// <summary>发起流程（对应源 POST /workflow/task/startWorkFlow）</summary>
public sealed record StartFlowCommand(FlowStartBo Body) : ICommand<FlowStartVo>, ITransactionalCommand;

/// <summary>办理任务（对应源 POST /workflow/task/completeTask：通过/退回/任意跳转）</summary>
public sealed record CompleteFlowTaskCommand(FlowCompleteBo Body, int? ExpectedVersion = null,
    string? IdempotencyKey = null) : ICommand<bool>, ITransactionalCommand;

/// <summary>终止流程（对应源 POST /workflow/task/terminationTask）</summary>
public sealed record TerminateFlowTaskCommand(FlowTerminateBo Body) : ICommand<bool>, ITransactionalCommand;

/// <summary>撤销流程（对应源 POST /workflow/instance/cancelProcessApply）</summary>
public sealed record CancelFlowCommand(FlowCancelBo Body) : ICommand<bool>, ITransactionalCommand;

/// <summary>作废流程（对应源 POST /workflow/instance/invalid）</summary>
public sealed record InvalidFlowCommand(FlowInvalidBo Body) : ICommand<bool>, ITransactionalCommand;

/// <summary>挂起/激活实例（对应源 PUT /workflow/instance/active/{id}?active=）</summary>
public sealed record ActivateFlowCommand(long InstanceId, bool Active) : ICommand<bool>, ITransactionalCommand;

/// <summary>更新流程变量（对应源 PUT /workflow/instance/updateVariable）</summary>
public sealed record UpdateFlowVariableCommand(FlowVariableBo Body) : ICommand<bool>, ITransactionalCommand;

/// <summary>任务协作操作（对应源 POST /workflow/task/taskOperation/{taskOperation}：转办/委派/加签/减签）</summary>
public sealed record FlowTaskOperationCommand(string Operation, FlowTaskOperationBo Body,
    int? ExpectedVersion = null, string? IdempotencyKey = null) : ICommand<bool>, ITransactionalCommand;

/// <summary>按实例 id 删除流程实例（对应源 DELETE /workflow/instance/deleteByInstanceIds/{ids}）</summary>
public sealed record DeleteFlowInstancesCommand(long[] InstanceIds) : ICommand<bool>, ITransactionalCommand;

/// <summary>按业务 id 删除流程实例（对应源 DELETE /workflow/instance/deleteByBusinessIds/{businessIds}）</summary>
public sealed record DeleteFlowInstancesByBusinessIdsCommand(string[] BusinessIds)
    : ICommand<bool>, ITransactionalCommand;

/// <summary>按实例 id 删除已结束的流程实例（对应源 DELETE /workflow/instance/deleteHisByInstanceIds/{ids}）</summary>
public sealed record DeleteHistoryFlowInstancesCommand(long[] InstanceIds) : ICommand<bool>, ITransactionalCommand;

/// <summary>驳回到申请人（对应源 POST /workflow/task/backProcess）</summary>
public sealed record BackProcessCommand(FlowBackProcessBo Body, int? ExpectedVersion = null,
    string? IdempotencyKey = null) : ICommand<bool>, ITransactionalCommand;

/// <summary>批量改派（对应源 PUT /workflow/task/updateAssignee/{userId}）</summary>
public sealed record UpdateTaskAssigneeCommand(IReadOnlyList<long> TaskIdList, string UserId)
    : ICommand<bool>, ITransactionalCommand;

/// <summary>催办（对应源 POST /workflow/task/urgeTask）</summary>
public sealed record UrgeFlowTaskCommand(FlowUrgeTaskBo Body) : ICommand<int>, ITransactionalCommand;

/// <summary>
/// 拿回（源 warm-flow TaskServiceImpl.revoke；本端新增端点 POST /workflow/task/takeBack）：
/// 按已办历史任务 id 撤回自己刚办结的任务，流程回到该节点重新待办。
/// </summary>
public sealed record TakeBackFlowTaskCommand(FlowTakeBackBo Body) : ICommand<bool>, ITransactionalCommand;

/// <summary>候选任务认领（本端新增端点 POST /workflow/task/claimTask/{taskId}）：仅无人可审的候选池待办可认领</summary>
public sealed record ClaimFlowTaskCommand(long TaskId, int? ExpectedVersion = null,
    string? IdempotencyKey = null) : ICommand<bool>, ITransactionalCommand;

/// <summary>强制跳转（本端新增端点 POST /workflow/task/jump）：管理员把当前待办推到指定审批节点</summary>
public sealed record JumpFlowTaskCommand(FlowJumpBo Body) : ICommand<bool>, ITransactionalCommand;

/// <summary>复活已结束实例（本端新增端点 POST /workflow/instance/revive）</summary>
public sealed record ReviveFlowInstanceCommand(FlowReviveBo Body) : ICommand<bool>, ITransactionalCommand;

/// <summary>实例版本迁移（在途待办迁到同流程编码的另一个已发布版本，按节点映射改写）</summary>
public sealed record MigrateFlowInstanceCommand(FlowMigrateBo Body) : ICommand<bool>, ITransactionalCommand;

/// <summary>标记抄送已读（本端新增端点 POST /workflow/task/ccRead/{hisTaskId}）：仅本人的抄送行可标记</summary>
public sealed record MarkFlowCcReadCommand(long HisTaskId) : ICommand<bool>, ITransactionalCommand;

/// <summary>
/// 批量审批（本端新增端点 POST /workflow/task/batchApprove）：
/// 逐条以 <see cref="CompleteFlowTaskCommand"/> 独立成事务办理，失败项只记明细不影响成功项。
/// </summary>
public sealed record BatchApproveFlowTasksCommand(FlowBatchApproveBo Body)
    : ICommand<FlowBatchApproveVo>;

/// <summary>发起流程 Handler：返回实例 id + 申请节点待办 id（前端办理弹窗需要 taskId）</summary>
public sealed class StartFlowCommandHandler(WorkflowEngine engine, IFlowEngineRepository runtime)
    : ICommandHandler<StartFlowCommand, FlowStartVo>
{
    public async ValueTask<FlowStartVo> Handle(StartFlowCommand command, CancellationToken cancellationToken)
    {
        var instanceId = await engine.StartAsync(command.Body, cancellationToken);
        var tasks = await runtime.GetTasksAsync(instanceId, cancellationToken);
        return new FlowStartVo
        {
            ProcessInstanceId = instanceId,
            TaskId = tasks.OrderBy(task => task.CreateTime).FirstOrDefault()?.Id
        };
    }
}

/// <summary>
/// 办理任务 Handler：保留业务表单路径；在线表单节点必须走 <c>execute/handle</c>，
/// 否则会绕过节点字段权限的服务端兜底（hidden 剥离 / readonly 覆盖）。
/// </summary>
public sealed class CompleteFlowTaskCommandHandler(
    WorkflowEngine engine,
    IFlowEngineRepository runtime,
    FlowTaskWriteCoordinator writes) : ICommandHandler<CompleteFlowTaskCommand, bool>
{
    public async ValueTask<bool> Handle(CompleteFlowTaskCommand command, CancellationToken cancellationToken)
    {
        var taskId = command.Body.TaskId ?? throw new DomainException("任务id不能为空");
        return await writes.ExecuteAsync(taskId, command.ExpectedVersion, command.IdempotencyKey,
            "completeTask", command.Body, async ct =>
            {
                await EnsureNotOnlineFormNode(taskId, ct);
                return await engine.CompleteAsync(command.Body, ct);
            }, cancellationToken);
    }

    private async Task EnsureNotOnlineFormNode(long? taskId, CancellationToken cancellationToken)
    {
        if (taskId is not { } id)
        {
            return;
        }
        var task = await runtime.GetTaskAsync(id, cancellationToken);
        if (task is null)
        {
            return;
        }
        // 任务行绑定快照即生效绑定（发起时已把定义级默认落到开始节点）
        var binding = WorkflowFormBinding.FromStorage(task.FormBinding);
        if (binding.IsOnline)
        {
            throw new DomainException("在线表单节点必须通过办理接口提交表单数据");
        }
    }
}

/// <summary>终止流程 Handler</summary>
public sealed class TerminateFlowTaskCommandHandler(WorkflowEngine engine)
    : ICommandHandler<TerminateFlowTaskCommand, bool>
{
    public async ValueTask<bool> Handle(TerminateFlowTaskCommand command, CancellationToken cancellationToken)
        => await engine.TerminateAsync(command.Body, cancellationToken);
}

/// <summary>撤销流程 Handler</summary>
public sealed class CancelFlowCommandHandler(WorkflowEngine engine) : ICommandHandler<CancelFlowCommand, bool>
{
    public async ValueTask<bool> Handle(CancelFlowCommand command, CancellationToken cancellationToken)
        => await engine.CancelAsync(command.Body, cancellationToken);
}

/// <summary>作废流程 Handler</summary>
public sealed class InvalidFlowCommandHandler(WorkflowEngine engine) : ICommandHandler<InvalidFlowCommand, bool>
{
    public async ValueTask<bool> Handle(InvalidFlowCommand command, CancellationToken cancellationToken)
        => await engine.InvalidAsync(command.Body, cancellationToken);
}

/// <summary>挂起/激活 Handler</summary>
public sealed class ActivateFlowCommandHandler(WorkflowEngine engine) : ICommandHandler<ActivateFlowCommand, bool>
{
    public async ValueTask<bool> Handle(ActivateFlowCommand command, CancellationToken cancellationToken)
        => await engine.ActivateAsync(command.InstanceId, command.Active, cancellationToken);
}

/// <summary>变量更新 Handler</summary>
public sealed class UpdateFlowVariableCommandHandler(WorkflowEngine engine)
    : ICommandHandler<UpdateFlowVariableCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateFlowVariableCommand command, CancellationToken cancellationToken)
        => await engine.UpdateVariableAsync(command.Body, cancellationToken);
}

/// <summary>任务协作操作 Handler（路由 taskOperation/{taskOperation}，对应源 TaskOperationBo）</summary>
public sealed class FlowTaskOperationCommandHandler(WorkflowEngine engine, FlowTaskWriteCoordinator writes)
    : ICommandHandler<FlowTaskOperationCommand, bool>
{
    public async ValueTask<bool> Handle(FlowTaskOperationCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var taskId = body.TaskId ?? throw new DomainException("任务id不能为空");
        return await writes.ExecuteAsync(taskId, command.ExpectedVersion, command.IdempotencyKey,
            $"taskOperation:{command.Operation}", body,
            ct => ExecuteAsync(command, engine, ct), cancellationToken);
    }

    private static async Task<bool> ExecuteAsync(FlowTaskOperationCommand command, WorkflowEngine engine,
        CancellationToken cancellationToken)
    {
        var body = command.Body;
        var taskId = body.TaskId!.Value;
        var operation = command.Operation?.Trim().ToLowerInvariant().Replace("_", string.Empty);
        var message = body.Message;
        return operation switch
        {
            "transfertask" or "transfer" =>
                await engine.TransferAsync(taskId, SingleUser(body), message, cancellationToken),
            "delegatetask" or "delegate" or "depute" =>
                await engine.DeputeAsync(taskId, SingleUser(body), message, cancellationToken),
            "addsignature" or "addsign" =>
                await engine.AddSignatureAsync(taskId, MultiUsers(body), message, cancellationToken),
            "reductionsignature" or "reducesignature" or "reducesign" or "removesignature" =>
                await engine.ReduceSignatureAsync(taskId, MultiUsers(body), message, cancellationToken),
            _ => throw new DomainException($"未知的任务操作类型[{command.Operation}]")
        };
    }

    /// <summary>委派/转办人：单值 userId</summary>
    private static IReadOnlyList<string> SingleUser(FlowTaskOperationBo body)
    {
        var userId = body.UserId?.Trim();
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new DomainException("委派/转办人id不能为空");
        }
        return [userId];
    }

    /// <summary>加签/减签人：多值 userIds</summary>
    private static List<string> MultiUsers(FlowTaskOperationBo body)
    {
        var users = (body.UserIds ?? [])
            .Select(id => id?.Trim())
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!)
            .ToList();
        if (users.Count == 0)
        {
            throw new DomainException("加签/减签id不能为空");
        }
        return users;
    }
}

/// <summary>按实例 id 删除 Handler</summary>
public sealed class DeleteFlowInstancesCommandHandler(WorkflowEngine engine)
    : ICommandHandler<DeleteFlowInstancesCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteFlowInstancesCommand command, CancellationToken cancellationToken)
        => await engine.DeleteByInstanceIdsAsync(command.InstanceIds, cancellationToken);
}

/// <summary>按业务 id 删除 Handler</summary>
public sealed class DeleteFlowInstancesByBusinessIdsCommandHandler(WorkflowEngine engine)
    : ICommandHandler<DeleteFlowInstancesByBusinessIdsCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteFlowInstancesByBusinessIdsCommand command, CancellationToken cancellationToken)
        => await engine.DeleteByBusinessIdsAsync(command.BusinessIds, cancellationToken);
}

/// <summary>按实例 id 删除已结束实例 Handler</summary>
public sealed class DeleteHistoryFlowInstancesCommandHandler(WorkflowEngine engine)
    : ICommandHandler<DeleteHistoryFlowInstancesCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteHistoryFlowInstancesCommand command, CancellationToken cancellationToken)
        => await engine.DeleteFinishedByInstanceIdsAsync(command.InstanceIds, cancellationToken);
}

/// <summary>驳回到申请人 Handler</summary>
public sealed class BackProcessCommandHandler(WorkflowEngine engine, FlowTaskWriteCoordinator writes)
    : ICommandHandler<BackProcessCommand, bool>
{
    public async ValueTask<bool> Handle(BackProcessCommand command, CancellationToken cancellationToken)
    {
        if (command.Body.TaskId is not { } taskId)
        {
            throw new DomainException("任务id不能为空");
        }
        return await writes.ExecuteAsync(taskId, command.ExpectedVersion, command.IdempotencyKey,
            "backProcess", command.Body,
            ct => engine.BackProcessAsync(taskId, command.Body.NodeCode, command.Body.Message,
                command.Body.FileId, ct), cancellationToken);
    }
}

/// <summary>批量改派 Handler</summary>
public sealed class UpdateTaskAssigneeCommandHandler(WorkflowEngine engine)
    : ICommandHandler<UpdateTaskAssigneeCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateTaskAssigneeCommand command, CancellationToken cancellationToken)
    {
        if (command.TaskIdList.Count == 0)
        {
            throw new DomainException("任务id不能为空");
        }
        return await engine.UpdateAssigneeAsync(command.TaskIdList, command.UserId, cancellationToken);
    }
}

/// <summary>拿回 Handler：按历史任务 id 撤回，位置权限与"后续是否已办理"由引擎判定</summary>
public sealed class TakeBackFlowTaskCommandHandler(WorkflowEngine engine)
    : ICommandHandler<TakeBackFlowTaskCommand, bool>
{
    public async ValueTask<bool> Handle(TakeBackFlowTaskCommand command, CancellationToken cancellationToken)
    {
        var hisTaskId = command.Body.HisTaskId ?? throw new DomainException("历史任务id不能为空");
        return await engine.TakeBackAsync(hisTaskId, command.Body.Message, cancellationToken);
    }
}

/// <summary>候选任务认领 Handler</summary>
public sealed class ClaimFlowTaskCommandHandler(WorkflowEngine engine, FlowTaskWriteCoordinator writes)
    : ICommandHandler<ClaimFlowTaskCommand, bool>
{
    public async ValueTask<bool> Handle(ClaimFlowTaskCommand command, CancellationToken cancellationToken)
        => await writes.ExecuteAsync(command.TaskId, command.ExpectedVersion, command.IdempotencyKey,
            "claimTask", command,
            ct => engine.ClaimTaskAsync(command.TaskId, ct), cancellationToken);
}

/// <summary>强制跳转 Handler（节点白名单与状态合法性由引擎判定）</summary>
public sealed class JumpFlowTaskCommandHandler(WorkflowEngine engine)
    : ICommandHandler<JumpFlowTaskCommand, bool>
{
    public async ValueTask<bool> Handle(JumpFlowTaskCommand command, CancellationToken cancellationToken)
    {
        var taskId = command.Body.TaskId ?? throw new DomainException("任务id不能为空");
        if (string.IsNullOrWhiteSpace(command.Body.NodeCode))
        {
            throw new DomainException("跳转目标节点不能为空");
        }
        return await engine.JumpAsync(taskId, command.Body.NodeCode.Trim(), command.Body.Message, cancellationToken);
    }
}

/// <summary>复活 Handler</summary>
public sealed class ReviveFlowInstanceCommandHandler(WorkflowEngine engine)
    : ICommandHandler<ReviveFlowInstanceCommand, bool>
{
    public async ValueTask<bool> Handle(ReviveFlowInstanceCommand command, CancellationToken cancellationToken)
    {
        var instanceId = command.Body.InstanceId ?? throw new DomainException("流程实例id不能为空");
        return await engine.ReviveInstanceAsync(instanceId, command.Body.NodeCode, command.Body.Message,
            cancellationToken);
    }
}

/// <summary>实例版本迁移 Handler</summary>
public sealed class MigrateFlowInstanceCommandHandler(WorkflowEngine engine)
    : ICommandHandler<MigrateFlowInstanceCommand, bool>
{
    public async ValueTask<bool> Handle(MigrateFlowInstanceCommand command, CancellationToken cancellationToken)
    {
        var instanceId = command.Body.InstanceId ?? throw new DomainException("流程实例id不能为空");
        var targetDefinitionId = command.Body.TargetDefinitionId
                                 ?? throw new DomainException("目标流程版本不能为空");
        return await engine.MigrateInstanceAsync(instanceId, targetDefinitionId, command.Body.NodeMapping,
            cancellationToken);
    }
}

/// <summary>标记抄送已读 Handler（仓储层按 接收人=当前用户 限定，重复标记幂等）</summary>
public sealed class MarkFlowCcReadCommandHandler(IFlowEngineRepository runtime, ICurrentUser currentUser)
    : ICommandHandler<MarkFlowCcReadCommand, bool>
{
    public async ValueTask<bool> Handle(MarkFlowCcReadCommand command, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            throw new DomainException("未登录，不能标记抄送已读");
        }
        return await runtime.MarkCcReadAsync(command.HisTaskId, userId, cancellationToken);
    }
}

/// <summary>
/// 批量审批 Handler：不对整批开事务，逐条 Send <see cref="CompleteFlowTaskCommand"/>
/// （该命令自带事务边界与在线表单守卫），任何一条失败只登记明细，已成功的条目保持提交。
/// </summary>
public sealed partial class BatchApproveFlowTasksCommandHandler(
    IMediator mediator,
    IFlowEngineRepository runtime,
    ILogger<BatchApproveFlowTasksCommandHandler> logger)
    : ICommandHandler<BatchApproveFlowTasksCommand, FlowBatchApproveVo>
{
    public async ValueTask<FlowBatchApproveVo> Handle(BatchApproveFlowTasksCommand command,
        CancellationToken cancellationToken)
    {
        var taskIds = (command.Body.TaskIds ?? [])
            .Where(id => id > 0)
            .Distinct()
            .ToList();
        if (taskIds.Count == 0)
        {
            throw new DomainException("任务id不能为空");
        }

        var result = new FlowBatchApproveVo();
        foreach (var taskId in taskIds)
        {
            FlowTask? task = null;
            try
            {
                task = await runtime.GetTaskAsync(taskId, cancellationToken);
                await mediator.Send(new CompleteFlowTaskCommand(new FlowCompleteBo
                {
                    TaskId = taskId,
                    SkipType = WorkflowSkipType.Pass,
                    Message = command.Body.Message
                }), cancellationToken);
                result.SuccessCount++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogBatchItemFailed(logger, taskId, ex);
                result.Failures.Add(new FlowBatchApproveFailureVo
                {
                    TaskId = taskId,
                    NodeName = task?.NodeName,
                    Reason = ex.Message
                });
            }
        }

        return result;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "批量审批任务 {TaskId} 失败，已跳过并继续后续条目")]
    private static partial void LogBatchItemFailed(ILogger logger, long taskId, Exception exception);
}

/// <summary>催办 Handler（经站内消息端口发布，落库 + 跨节点推送）</summary>
public sealed class UrgeFlowTaskCommandHandler(WorkflowUrgeService urgeService)
    : ICommandHandler<UrgeFlowTaskCommand, int>
{
    public async ValueTask<int> Handle(UrgeFlowTaskCommand command, CancellationToken cancellationToken)
    {
        var taskIds = command.Body.TaskIdList ?? [];
        if (taskIds.Count == 0)
        {
            throw new DomainException("任务id不能为空");
        }

        var sent = await urgeService.UrgeAsync(taskIds, command.Body.Message, cancellationToken);
        if (sent == 0)
        {
            throw new DomainException("当前任务没有可催办的办理人!");
        }
        return sent;
    }
}

/// <summary>发起/办理入参校验（业务 id、任务 id 必填）</summary>
public sealed class FlowStartBoValidator : FluentValidation.AbstractValidator<FlowStartBo>
{
    public FlowStartBoValidator()
    {
        RuleFor(x => x.BusinessId).NotEmpty().WithMessage("业务id不能为空");
        RuleFor(x => x.ExpectedRevision).NotEmpty().WithMessage("期望设计修订号不能为空");
        RuleFor(x => x).Must(x => !string.IsNullOrWhiteSpace(x.FlowCode) || x.DefinitionId.HasValue)
            .WithMessage("流程编码与流程定义id不能同时为空");
    }
}

/// <summary>办理任务命令校验</summary>
public sealed class CompleteFlowTaskCommandValidator
    : FluentValidation.AbstractValidator<CompleteFlowTaskCommand>
{
    public CompleteFlowTaskCommandValidator()
    {
        RuleFor(x => x.Body.TaskId).NotNull().WithMessage("任务id不能为空");
    }
}

/// <summary>发起流程命令校验</summary>
public sealed class StartFlowCommandValidator : FluentValidation.AbstractValidator<StartFlowCommand>
{
    public StartFlowCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new FlowStartBoValidator());
    }
}
