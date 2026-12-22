using System.Globalization;

using FluentValidation;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>发起流程</summary>
public sealed record StartFlowCommand(FlowStartBo Body, string? IdempotencyKey = null)
    : ICommand<FlowStartVo>, ITransactionalCommand;

/// <summary>发起流程 Handler：返回实例 id + 申请节点待办 id（前端办理弹窗需要 taskId）</summary>
public sealed class StartFlowCommandHandler(
    WorkflowEngine engine,
    IFlowEngineRepository runtime,
    FlowStartWriteCoordinator starts)
    : ICommandHandler<StartFlowCommand, FlowStartVo>
{
    public async ValueTask<FlowStartVo> Handle(StartFlowCommand command, CancellationToken cancellationToken)
        => await starts.ExecuteAsync(command.IdempotencyKey, "taskStart",
            command.Body.FlowCode ?? command.Body.DefinitionId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            command.Body, async ct => await StartCoreAsync(command.Body, ct), cancellationToken);

    private async ValueTask<FlowStartVo> StartCoreAsync(FlowStartBo body, CancellationToken cancellationToken)
    {
        var instanceId = await engine.StartAsync(body, cancellationToken);
        var tasks = await runtime.GetTasksAsync(instanceId, cancellationToken);
        return new FlowStartVo
        {
            ProcessInstanceId = instanceId,
            TaskId = tasks.OrderBy(task => task.CreateTime).FirstOrDefault()?.Id
        };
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

/// <summary>发起流程命令校验</summary>
public sealed class StartFlowCommandValidator : FluentValidation.AbstractValidator<StartFlowCommand>
{
    public StartFlowCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new FlowStartBoValidator());
    }
}
