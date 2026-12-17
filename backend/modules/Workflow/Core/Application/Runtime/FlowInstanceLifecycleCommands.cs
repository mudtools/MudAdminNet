using FluentValidation;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>终止流程</summary>
public sealed record TerminateFlowTaskCommand(FlowTerminateBo Body) : ICommand<bool>, ITransactionalCommand;

/// <summary>终止流程 Handler</summary>
public sealed class TerminateFlowTaskCommandHandler(WorkflowEngine engine)
    : ICommandHandler<TerminateFlowTaskCommand, bool>
{
    public async ValueTask<bool> Handle(TerminateFlowTaskCommand command, CancellationToken cancellationToken)
        => await engine.TerminateAsync(command.Body, cancellationToken);
}

/// <summary>撤销流程</summary>
public sealed record CancelFlowCommand(FlowCancelBo Body) : ICommand<bool>, ITransactionalCommand;

/// <summary>撤销流程 Handler</summary>
public sealed class CancelFlowCommandHandler(WorkflowEngine engine) : ICommandHandler<CancelFlowCommand, bool>
{
    public async ValueTask<bool> Handle(CancelFlowCommand command, CancellationToken cancellationToken)
        => await engine.CancelAsync(command.Body, cancellationToken);
}

/// <summary>作废流程</summary>
public sealed record InvalidFlowCommand(FlowInvalidBo Body) : ICommand<bool>, ITransactionalCommand;

/// <summary>作废流程 Handler</summary>
public sealed class InvalidFlowCommandHandler(WorkflowEngine engine) : ICommandHandler<InvalidFlowCommand, bool>
{
    public async ValueTask<bool> Handle(InvalidFlowCommand command, CancellationToken cancellationToken)
        => await engine.InvalidAsync(command.Body, cancellationToken);
}

/// <summary>挂起/激活实例</summary>
public sealed record ActivateFlowCommand(long InstanceId, bool Active) : ICommand<bool>, ITransactionalCommand;

/// <summary>挂起/激活 Handler</summary>
public sealed class ActivateFlowCommandHandler(WorkflowEngine engine) : ICommandHandler<ActivateFlowCommand, bool>
{
    public async ValueTask<bool> Handle(ActivateFlowCommand command, CancellationToken cancellationToken)
        => await engine.ActivateAsync(command.InstanceId, command.Active, cancellationToken);
}

/// <summary>更新流程变量</summary>
public sealed record UpdateFlowVariableCommand(FlowVariableBo Body) : ICommand<bool>, ITransactionalCommand;

/// <summary>变量更新 Handler</summary>
public sealed class UpdateFlowVariableCommandHandler(WorkflowEngine engine)
    : ICommandHandler<UpdateFlowVariableCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateFlowVariableCommand command, CancellationToken cancellationToken)
        => await engine.UpdateVariableAsync(command.Body, cancellationToken);
}

/// <summary>按实例 id 删除流程实例</summary>
public sealed record DeleteFlowInstancesCommand(long[] InstanceIds) : ICommand<bool>, ITransactionalCommand;

/// <summary>按实例 id 删除 Handler</summary>
public sealed class DeleteFlowInstancesCommandHandler(WorkflowEngine engine)
    : ICommandHandler<DeleteFlowInstancesCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteFlowInstancesCommand command, CancellationToken cancellationToken)
        => await engine.DeleteByInstanceIdsAsync(command.InstanceIds, cancellationToken);
}

/// <summary>按业务 id 删除流程实例</summary>
public sealed record DeleteFlowInstancesByBusinessIdsCommand(string[] BusinessIds)
    : ICommand<bool>, ITransactionalCommand;

/// <summary>按业务 id 删除 Handler</summary>
public sealed class DeleteFlowInstancesByBusinessIdsCommandHandler(WorkflowEngine engine)
    : ICommandHandler<DeleteFlowInstancesByBusinessIdsCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteFlowInstancesByBusinessIdsCommand command, CancellationToken cancellationToken)
        => await engine.DeleteByBusinessIdsAsync(command.BusinessIds, cancellationToken);
}

/// <summary>按实例 id 删除已结束的流程实例</summary>
public sealed record DeleteHistoryFlowInstancesCommand(long[] InstanceIds) : ICommand<bool>, ITransactionalCommand;

/// <summary>按实例 id 删除已结束实例 Handler</summary>
public sealed class DeleteHistoryFlowInstancesCommandHandler(WorkflowEngine engine)
    : ICommandHandler<DeleteHistoryFlowInstancesCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteHistoryFlowInstancesCommand command, CancellationToken cancellationToken)
        => await engine.DeleteFinishedByInstanceIdsAsync(command.InstanceIds, cancellationToken);
}
