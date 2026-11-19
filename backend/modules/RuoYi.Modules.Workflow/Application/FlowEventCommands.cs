using Microsoft.Extensions.Logging;

using RuoYi.Api.Contracts.Commands;
using RuoYi.Modules.Workflow.Application.Ports;
using RuoYi.Modules.Workflow.Domain;
using RuoYi.Modules.Workflow.Dtos;

namespace RuoYi.Modules.Workflow.Application;

/// <summary>
/// 投递消息事件（唤醒实例上的 MESSAGE_CATCH / MESSAGE_BOUNDARY 等待；
/// 未指定实例且无对应实例时按事件名匹配 MESSAGE_START 启动新实例）；返回触发条数
/// </summary>
public sealed record DeliverEventMessageCommand(string EventName, FlowEventMessageBo Body)
    : ICommand<int>, ITransactionalCommand;

/// <summary>扫描到期定时事件（TIMER_CATCH/TIMER_BOUNDARY 唤醒实例 / TIMER_START 启动实例）；返回触发条数</summary>
public sealed record ScanEventTimersCommand(int Limit) : ICommand<int>, ITransactionalCommand;

/// <summary>手动补发启动事件任务（对应源 POST /workflow/eventWait/trigger）；返回新建实例 id</summary>
public sealed record TriggerTimerStartCommand(FlowTimerTriggerBo Body) : ICommand<long>, ITransactionalCommand;

/// <summary>复活已死的事件等待记录（对应源 POST /workflow/eventWait/{id}/revive）</summary>
public sealed record ReviveEventWaitCommand(long Id) : ICommand<bool>, ITransactionalCommand;

/// <summary>
/// 消息投递 Handler：
/// ① 指定实例（实例 id 或已存在的业务 id）→ 逐条触发该实例上的消息等待行；
/// ② 两者均未命中 → 视为消息启动：按事件名匹配 MESSAGE_START 订阅行，逐条新建实例
/// （业务主键显式传入时只允许命中唯一订阅，避免同一业务重复起流程）。
/// </summary>
public sealed class DeliverEventMessageCommandHandler(IFlowEngineRepository repository, WarmFlowEngine engine,
    ILogger<DeliverEventMessageCommandHandler> logger)
    : ICommandHandler<DeliverEventMessageCommand, int>
{
    public async ValueTask<int> Handle(DeliverEventMessageCommand command, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(command.EventName))
        {
            throw new DomainException("事件名称不能为空");
        }

        var businessId = command.Body.BusinessId?.Trim();
        long? instanceId = command.Body.InstanceId;
        if (instanceId is null && !string.IsNullOrWhiteSpace(businessId))
        {
            var instance = await repository.GetInstanceByBusinessIdAsync(businessId!, ct);
            instanceId = instance?.Id;
        }

        if (instanceId is not null)
        {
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

        var startWaits = await repository.GetMessageStartWaitsAsync(command.EventName, ct);
        if (startWaits.Count == 0)
        {
            throw new DomainException(string.IsNullOrWhiteSpace(businessId)
                ? "流程实例id与业务id不能同时为空"
                : WorkflowMessages.INSTANCE_NOT_FOUND);
        }
        if (!string.IsNullOrWhiteSpace(businessId) && startWaits.Count > 1)
        {
            throw new DomainException(
                $"事件[{command.EventName}]匹配到 {startWaits.Count} 个消息启动定义，请指定实例 id，或为各定义使用不同事件名");
        }

        var started = 0;
        foreach (var wait in startWaits)
        {
            if (!string.IsNullOrWhiteSpace(command.Body.Payload))
            {
                wait.Payload = command.Body.Payload;
                await repository.UpdateEventWaitAsync(wait, ct);
            }

            if (await engine.TryStartFromWaitAsync(wait.Id, businessId, null, advanceWait: true, ct: ct) is not null)
            {
                started++;
            }
        }

        logger.LogInformation("消息事件[{EventName}]启动流程 {Count} 个实例", command.EventName, started);
        return started;
    }
}

/// <summary>
/// 定时扫描 Handler：到期等待行逐条触发，单条失败记 RETRY 并写 last_error（不阻断整批）。
/// TIMER_CATCH/TIMER_BOUNDARY 唤醒等待待办；TIMER_START 新建实例（申请节点自动通过）。
/// </summary>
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

                var triggered = wait.EventType == WorkflowEventType.TIMER_START
                    ? await engine.TryStartFromWaitAsync(wait.Id, null, null, advanceWait: true, ct: ct) is not null
                    : await engine.FireEventAsync(wait.Id, null, ct);

                if (triggered)
                {
                    fired++;
                }
            }
            catch (Exception ex)
            {
                wait.Status = WorkflowEventWaitStatus.RETRY;
                wait.RetryCount = (wait.RetryCount ?? 0) + 1;
                wait.LastError = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                wait.RetryAt = DateTime.Now.AddMinutes(5);
                await repository.UpdateEventWaitAsync(wait, ct);
            }
        }
        return fired;
    }
}

/// <summary>手动补发 Handler（不推进等待行；定时启动与消息启动订阅均可用）</summary>
public sealed class TriggerTimerStartCommandHandler(WarmFlowEngine engine)
    : ICommandHandler<TriggerTimerStartCommand, long>
{
    public async ValueTask<long> Handle(TriggerTimerStartCommand command, CancellationToken ct)
    {
        if (command.Body.WaitId is not { } waitId)
        {
            throw new DomainException("事件等待记录主键不能为空");
        }

        var instanceId = await engine.TryStartFromWaitAsync(waitId, command.Body.BusinessId,
            command.Body.Variables, advanceWait: false, ct: ct);
        return instanceId ?? throw new DomainException("启动事件未产生实例，请检查等待记录");
    }
}

/// <summary>复活 Handler</summary>
public sealed class ReviveEventWaitCommandHandler(WarmFlowEngine engine)
    : ICommandHandler<ReviveEventWaitCommand, bool>
{
    public async ValueTask<bool> Handle(ReviveEventWaitCommand command, CancellationToken ct)
        => await engine.ReviveEventAsync(command.Id, ct);
}