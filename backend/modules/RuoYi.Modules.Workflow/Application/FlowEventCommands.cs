using RuoYi.Api.Contracts.Commands;
using RuoYi.Modules.Workflow.Application.Ports;
using RuoYi.Modules.Workflow.Domain;
using RuoYi.Modules.Workflow.Dtos;

namespace RuoYi.Modules.Workflow.Application;

/// <summary>投递消息事件（唤醒实例上的 MESSAGE_CATCH 等待）；返回触发条数</summary>
public sealed record DeliverEventMessageCommand(string EventName, FlowEventMessageBo Body)
    : ICommand<int>, ITransactionalCommand;

/// <summary>扫描到期定时事件（TIMER_CATCH）；返回触发条数</summary>
public sealed record ScanEventTimersCommand(int Limit) : ICommand<int>, ITransactionalCommand;

/// <summary>消息投递 Handler（按事件名 + 实例定位等待行，逐条触发）</summary>
public sealed class DeliverEventMessageCommandHandler(IFlowEngineRepository repository, WarmFlowEngine engine)
    : ICommandHandler<DeliverEventMessageCommand, int>
{
    public async ValueTask<int> Handle(DeliverEventMessageCommand command, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(command.EventName))
        {
            throw new DomainException("事件名称不能为空");
        }

        long? instanceId = command.Body.InstanceId;
        if (instanceId is null && !string.IsNullOrWhiteSpace(command.Body.BusinessId))
        {
            var instance = await repository.GetInstanceByBusinessIdAsync(command.Body.BusinessId!, ct)
                           ?? throw new DomainException(WorkflowMessages.INSTANCE_NOT_FOUND);
            instanceId = instance.Id;
        }
        if (instanceId is null)
        {
            throw new DomainException("流程实例id与业务id不能同时为空");
        }

        var waits = await repository.GetMessageWaitsAsync(instanceId.Value, command.EventName, ct);
        var fired = 0;
        foreach (var wait in waits)
        {
            if (await engine.FireEventAsync(wait.Id, command.Body.Payload, ct))
            {
                fired++;
            }
        }
        return fired;
    }
}

/// <summary>定时扫描 Handler：到期等待行逐条触发，单条失败记 RETRY 并写 last_error（不阻断整批）</summary>
public sealed class ScanEventTimersCommandHandler(IFlowEngineRepository repository, WarmFlowEngine engine)
    : ICommandHandler<ScanEventTimersCommand, int>
{
    public async ValueTask<int> Handle(ScanEventTimersCommand command, CancellationToken ct)
    {
        var limit = command.Limit is > 0 and <= 500 ? command.Limit : 50;
        var waits = await repository.GetDueEventWaitsAsync(DateTime.Now, limit, ct);
        var fired = 0;
        foreach (var wait in waits)
        {
            try
            {
                if (wait.Status == WorkflowEventWaitStatus.RETRY)
                {
                    // 重试行恢复为 WAITING 后交给引擎（引擎只处理 WAITING）
                    wait.Status = WorkflowEventWaitStatus.WAITING;
                    await repository.UpdateEventWaitAsync(wait, ct);
                }

                if (await engine.FireEventAsync(wait.Id, null, ct))
                {
                    fired++;
                }
            }
            catch (Exception ex)
            {
                wait.Status = WorkflowEventWaitStatus.RETRY;
                wait.LastError = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                wait.RetryAt = DateTime.Now.AddMinutes(5);
                await repository.UpdateEventWaitAsync(wait, ct);
            }
        }
        return fired;
    }
}
