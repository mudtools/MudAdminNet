using FluentValidation;

using RuoYi.Api.Contracts.Commands;
using RuoYi.Modules.Workflow.Dtos;

namespace RuoYi.Modules.Workflow.Application;

// 办理写侧命令：统一委托 WarmFlowEngine（事务由 ITransactionalCommand → 管道 Behavior 承载），
// Handler 只做参数兜底与转调，业务规则集中在引擎内，便于单测与后续扩展（委派/转办/加减签）。

/// <summary>发起流程（对应源 POST /workflow/task/startWorkFlow）</summary>
public sealed record StartFlowCommand(FlowStartBo Body) : ICommand<long>, ITransactionalCommand;

/// <summary>办理任务（对应源 POST /workflow/task/completeTask：通过/退回/任意跳转）</summary>
public sealed record CompleteFlowTaskCommand(FlowCompleteBo Body) : ICommand<bool>, ITransactionalCommand;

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

/// <summary>任务协作操作（对应源 POST /workflow/task/taskOperation/{taskId}：转办/委派/加签/减签）</summary>
public sealed record FlowTaskOperationCommand(long TaskId, FlowTaskOperationBo Body)
    : ICommand<bool>, ITransactionalCommand;

/// <summary>按实例 id 删除流程实例（对应源 DELETE /workflow/instance/deleteByInstanceIds/{ids}）</summary>
public sealed record DeleteFlowInstancesCommand(long[] InstanceIds) : ICommand<bool>, ITransactionalCommand;

/// <summary>按业务 id 删除流程实例（对应源 DELETE /workflow/instance/deleteByBusinessIds/{businessIds}）</summary>
public sealed record DeleteFlowInstancesByBusinessIdsCommand(string[] BusinessIds)
    : ICommand<bool>, ITransactionalCommand;

/// <summary>按实例 id 删除已结束的流程实例（对应源 DELETE /workflow/instance/deleteHisByInstanceIds/{ids}）</summary>
public sealed record DeleteHistoryFlowInstancesCommand(long[] InstanceIds) : ICommand<bool>, ITransactionalCommand;

/// <summary>驳回到申请人（对应源 POST /workflow/task/backProcess）</summary>
public sealed record BackProcessCommand(FlowBackProcessBo Body) : ICommand<bool>, ITransactionalCommand;

/// <summary>批量改派（对应源 PUT /workflow/task/updateAssignee/{userId}）</summary>
public sealed record UpdateTaskAssigneeCommand(IReadOnlyList<long> TaskIdList, string UserId)
    : ICommand<bool>, ITransactionalCommand;

/// <summary>催办（对应源 POST /workflow/task/urgeTask）</summary>
public sealed record UrgeFlowTaskCommand(FlowUrgeTaskBo Body) : ICommand<int>, ITransactionalCommand;

/// <summary>发起流程 Handler</summary>
public sealed class StartFlowCommandHandler(WarmFlowEngine engine) : ICommandHandler<StartFlowCommand, long>
{
    public async ValueTask<long> Handle(StartFlowCommand command, CancellationToken ct)
        => await engine.StartAsync(command.Body, ct);
}

/// <summary>办理任务 Handler</summary>
public sealed class CompleteFlowTaskCommandHandler(WarmFlowEngine engine)
    : ICommandHandler<CompleteFlowTaskCommand, bool>
{
    public async ValueTask<bool> Handle(CompleteFlowTaskCommand command, CancellationToken ct)
        => await engine.CompleteAsync(command.Body, ct);
}

/// <summary>终止流程 Handler</summary>
public sealed class TerminateFlowTaskCommandHandler(WarmFlowEngine engine)
    : ICommandHandler<TerminateFlowTaskCommand, bool>
{
    public async ValueTask<bool> Handle(TerminateFlowTaskCommand command, CancellationToken ct)
        => await engine.TerminateAsync(command.Body, ct);
}

/// <summary>撤销流程 Handler</summary>
public sealed class CancelFlowCommandHandler(WarmFlowEngine engine) : ICommandHandler<CancelFlowCommand, bool>
{
    public async ValueTask<bool> Handle(CancelFlowCommand command, CancellationToken ct)
        => await engine.CancelAsync(command.Body, ct);
}

/// <summary>作废流程 Handler</summary>
public sealed class InvalidFlowCommandHandler(WarmFlowEngine engine) : ICommandHandler<InvalidFlowCommand, bool>
{
    public async ValueTask<bool> Handle(InvalidFlowCommand command, CancellationToken ct)
        => await engine.InvalidAsync(command.Body, ct);
}

/// <summary>挂起/激活 Handler</summary>
public sealed class ActivateFlowCommandHandler(WarmFlowEngine engine) : ICommandHandler<ActivateFlowCommand, bool>
{
    public async ValueTask<bool> Handle(ActivateFlowCommand command, CancellationToken ct)
        => await engine.ActivateAsync(command.InstanceId, command.Active, ct);
}

/// <summary>变量更新 Handler</summary>
public sealed class UpdateFlowVariableCommandHandler(WarmFlowEngine engine)
    : ICommandHandler<UpdateFlowVariableCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateFlowVariableCommand command, CancellationToken ct)
        => await engine.UpdateVariableAsync(command.Body, ct);
}

/// <summary>任务协作操作 Handler（按 type 分派到引擎，类型别名兼容驼峰与下划线写法）</summary>
public sealed class FlowTaskOperationCommandHandler(WarmFlowEngine engine)
    : ICommandHandler<FlowTaskOperationCommand, bool>
{
    public async ValueTask<bool> Handle(FlowTaskOperationCommand command, CancellationToken ct)
    {
        var body = command.Body;
        var handlers = body.Handlers ?? [];
        var type = body.Type?.Trim().ToLowerInvariant().Replace("_", string.Empty);

        return type switch
        {
            "transfer" => await engine.TransferAsync(command.TaskId, handlers, body.Message, ct),
            "depute" or "delegate" => await engine.DeputeAsync(command.TaskId, handlers, body.Message, ct),
            "addsignature" or "addsign" => await engine.AddSignatureAsync(command.TaskId, handlers, body.Message, ct),
            "reducesignature" or "reducesign" or "removesignature" =>
                await engine.ReduceSignatureAsync(command.TaskId, handlers, body.Message, ct),
            _ => throw new DomainException($"未知的任务操作类型[{body.Type}]")
        };
    }
}

/// <summary>按实例 id 删除 Handler</summary>
public sealed class DeleteFlowInstancesCommandHandler(WarmFlowEngine engine)
    : ICommandHandler<DeleteFlowInstancesCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteFlowInstancesCommand command, CancellationToken ct)
        => await engine.DeleteByInstanceIdsAsync(command.InstanceIds, ct);
}

/// <summary>按业务 id 删除 Handler</summary>
public sealed class DeleteFlowInstancesByBusinessIdsCommandHandler(WarmFlowEngine engine)
    : ICommandHandler<DeleteFlowInstancesByBusinessIdsCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteFlowInstancesByBusinessIdsCommand command, CancellationToken ct)
        => await engine.DeleteByBusinessIdsAsync(command.BusinessIds, ct);
}

/// <summary>按实例 id 删除已结束实例 Handler</summary>
public sealed class DeleteHistoryFlowInstancesCommandHandler(WarmFlowEngine engine)
    : ICommandHandler<DeleteHistoryFlowInstancesCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteHistoryFlowInstancesCommand command, CancellationToken ct)
        => await engine.DeleteFinishedByInstanceIdsAsync(command.InstanceIds, ct);
}

/// <summary>驳回到申请人 Handler</summary>
public sealed class BackProcessCommandHandler(WarmFlowEngine engine) : ICommandHandler<BackProcessCommand, bool>
{
    public async ValueTask<bool> Handle(BackProcessCommand command, CancellationToken ct)
    {
        if (command.Body.TaskId is not { } taskId)
        {
            throw new DomainException("任务id不能为空");
        }
        return await engine.BackProcessAsync(taskId, command.Body.Message, ct);
    }
}

/// <summary>批量改派 Handler</summary>
public sealed class UpdateTaskAssigneeCommandHandler(WarmFlowEngine engine)
    : ICommandHandler<UpdateTaskAssigneeCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateTaskAssigneeCommand command, CancellationToken ct)
    {
        if (command.TaskIdList.Count == 0)
        {
            throw new DomainException("任务id不能为空");
        }
        return await engine.UpdateAssigneeAsync(command.TaskIdList, command.UserId, ct);
    }
}

/// <summary>催办 Handler（经站内消息端口发布，落库 + 跨节点推送）</summary>
public sealed class UrgeFlowTaskCommandHandler(WorkflowUrgeService urgeService)
    : ICommandHandler<UrgeFlowTaskCommand, int>
{
    public async ValueTask<int> Handle(UrgeFlowTaskCommand command, CancellationToken ct)
    {
        var taskIds = command.Body.TaskIdList ?? [];
        if (taskIds.Count == 0)
        {
            throw new DomainException("任务id不能为空");
        }

        var sent = await urgeService.UrgeAsync(taskIds, command.Body.Message, ct);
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
