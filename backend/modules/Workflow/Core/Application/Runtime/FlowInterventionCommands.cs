using FluentValidation;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>强制跳转（本端新增端点 POST /workflow/task/jump）：管理员把当前待办推到指定审批节点</summary>
public sealed record JumpFlowTaskCommand(FlowJumpBo Body) : ICommand<bool>, ITransactionalCommand;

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

/// <summary>复活已结束实例（本端新增端点 POST /workflow/instance/revive）</summary>
public sealed record ReviveFlowInstanceCommand(FlowReviveBo Body) : ICommand<bool>, ITransactionalCommand;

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

/// <summary>实例版本迁移（在途待办迁到同流程编码的另一个已发布版本，按节点映射改写）</summary>
public sealed record MigrateFlowInstanceCommand(FlowMigrateBo Body) : ICommand<bool>, ITransactionalCommand;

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

/// <summary>标记抄送已读（本端新增端点 POST /workflow/task/ccRead/{hisTaskId}）：仅本人的抄送行可标记</summary>
public sealed record MarkFlowCcReadCommand(long HisTaskId) : ICommand<bool>, ITransactionalCommand;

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
/// 批量审批（本端新增端点 POST /workflow/task/batchApprove）：
/// 逐条以 <see cref="CompleteFlowTaskCommand"/> 独立成事务办理，失败项只记明细不影响成功项。
/// </summary>
public sealed record BatchApproveFlowTasksCommand(FlowBatchApproveBo Body)
    : ICommand<FlowBatchApproveVo>;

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
