using FluentValidation;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>办理任务（通过/退回/任意跳转）</summary>
public sealed record CompleteFlowTaskCommand(FlowCompleteBo Body, int? ExpectedVersion = null,
    string? IdempotencyKey = null) : ICommand<bool>, ITransactionalCommand;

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

/// <summary>办理任务命令校验</summary>
public sealed class CompleteFlowTaskCommandValidator
    : FluentValidation.AbstractValidator<CompleteFlowTaskCommand>
{
    public CompleteFlowTaskCommandValidator()
    {
        RuleFor(x => x.Body.TaskId).NotNull().WithMessage("任务id不能为空");
    }
}

/// <summary>任务协作操作</summary>
public sealed record FlowTaskOperationCommand(string Operation, FlowTaskOperationBo Body,
    int? ExpectedVersion = null, string? IdempotencyKey = null) : ICommand<bool>, ITransactionalCommand;

/// <summary>任务协作操作 Handler（路由 taskOperation/{taskOperation}）</summary>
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

/// <summary>驳回到申请人</summary>
public sealed record BackProcessCommand(FlowBackProcessBo Body, int? ExpectedVersion = null,
    string? IdempotencyKey = null) : ICommand<bool>, ITransactionalCommand;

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

/// <summary>批量改派</summary>
public sealed record UpdateTaskAssigneeCommand(IReadOnlyList<long> TaskIdList, string UserId)
    : ICommand<bool>, ITransactionalCommand;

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

/// <summary>催办</summary>
public sealed record UrgeFlowTaskCommand(FlowUrgeTaskBo Body) : ICommand<int>, ITransactionalCommand;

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

/// <summary>
/// 拿回（源 warm-flow TaskServiceImpl.revoke；本端新增端点 POST /workflow/task/takeBack）：
/// 按已办历史任务 id 撤回自己刚办结的任务，流程回到该节点重新待办。
/// </summary>
public sealed record TakeBackFlowTaskCommand(FlowTakeBackBo Body) : ICommand<bool>, ITransactionalCommand;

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

/// <summary>候选任务认领（本端新增端点 POST /workflow/task/claimTask/{taskId}）：仅无人可审的候选池待办可认领</summary>
public sealed record ClaimFlowTaskCommand(long TaskId, int? ExpectedVersion = null,
    string? IdempotencyKey = null) : ICommand<bool>, ITransactionalCommand;

/// <summary>候选任务认领 Handler</summary>
public sealed class ClaimFlowTaskCommandHandler(WorkflowEngine engine, FlowTaskWriteCoordinator writes)
    : ICommandHandler<ClaimFlowTaskCommand, bool>
{
    public async ValueTask<bool> Handle(ClaimFlowTaskCommand command, CancellationToken cancellationToken)
        => await writes.ExecuteAsync(command.TaskId, command.ExpectedVersion, command.IdempotencyKey,
            "claimTask", command,
            ct => engine.ClaimTaskAsync(command.TaskId, ct), cancellationToken);
}
