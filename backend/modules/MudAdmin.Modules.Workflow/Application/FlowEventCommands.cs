using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>
/// 投递消息事件（唤醒实例上的 MESSAGE_CATCH / MESSAGE_BOUNDARY 等待；
/// 未指定实例且无对应实例时按事件名匹配 MESSAGE_START 启动新实例）；返回触发条数
/// </summary>
public sealed record DeliverEventMessageCommand(string EventName, FlowEventMessageBo Body)
    : ICommand<int>, ITransactionalCommand;

/// <summary>
/// 扫描到期定时事件（TIMER_CATCH/TIMER_BOUNDARY 唤醒实例 / TIMER_START 启动实例）；返回触发条数。
/// 批处理不开事务：抢占与失败登记是单条原子更新，单行业务写入由 <see cref="FireDueEventCommand"/> 独立成事务。
/// </summary>
public sealed record ScanEventTimersCommand(int Limit) : ICommand<int>;

/// <summary>触发单条已抢占的到期事件（独立事务：失败整行回滚，由扫描侧另起事务登记重试）</summary>
public sealed record FireDueEventCommand(long EventWaitId, string LockOwner) : ICommand<bool>, ITransactionalCommand;

/// <summary>手动补发启动事件任务（对应源 POST /workflow/eventWait/trigger）；返回新建实例 id</summary>
public sealed record TriggerTimerStartCommand(FlowTimerTriggerBo Body) : ICommand<long>, ITransactionalCommand;

/// <summary>复活已死的事件等待记录（对应源 POST /workflow/eventWait/{id}/revive）</summary>
public sealed record ReviveEventWaitCommand(long Id) : ICommand<bool>, ITransactionalCommand;

/// <summary>
/// 消息投递 Handler：
/// ① 指定实例（实例 id 或已存在的业务 id）→ 逐条抢占并触发该实例上的消息等待行；
/// ② 两者均未命中 → 视为消息启动：按事件名匹配 MESSAGE_START 订阅行，逐条新建实例
/// （业务主键显式传入时只允许命中唯一订阅，避免同一业务重复起流程）。
/// </summary>
public sealed partial class DeliverEventMessageCommandHandler(IFlowEngineRepository repository, WorkflowEngine engine,
    IMediator mediator, TimeProvider timeProvider, ILogger<DeliverEventMessageCommandHandler> logger)
    : ICommandHandler<DeliverEventMessageCommand, int>
{
    public async ValueTask<int> Handle(DeliverEventMessageCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.EventName))
        {
            throw new DomainException("事件名称不能为空");
        }

        var businessId = command.Body.BusinessId?.Trim();
        long? instanceId = command.Body.InstanceId;
        if (instanceId is null && !string.IsNullOrWhiteSpace(businessId))
        {
            var instance = await repository.GetInstanceByBusinessIdAsync(businessId!, cancellationToken);
            instanceId = instance?.Id;
        }

        if (instanceId is not null)
        {
            var waits = await repository.GetMessageWaitsAsync(instanceId.Value, command.EventName, cancellationToken);
            var fired = 0;
            foreach (var wait in waits)
            {
                // 同一条等待行只允许一个投递方处理（多节点重复投递幂等）
                if (!await repository.TryLockEventWaitAsync(wait.Id, EventWaitLock.Owner(),
                        timeProvider.GetUtcNow().UtcDateTime.AddMinutes(EventWaitLock.LeaseMinutes), cancellationToken))
                {
                    continue;
                }

                if (await mediator.Send(new FireDueEventCommand(wait.Id, EventWaitLock.Owner()), cancellationToken))
                {
                    fired++;
                }
            }
            return fired;
        }

        var startWaits = await repository.GetMessageStartWaitsAsync(command.EventName, cancellationToken);
        if (startWaits.Count == 0)
        {
            throw new DomainException(string.IsNullOrWhiteSpace(businessId)
                ? "流程实例id与业务id不能同时为空"
                : WorkflowMessages.InstanceNotFound);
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
                await repository.UpdateEventWaitAsync(wait, cancellationToken);
            }

            if (await engine.TryStartFromWaitAsync(wait.Id, businessId, null, advanceWait: true, ct: cancellationToken) is not null)
            {
                started++;
            }
        }

        Log.LogInformation1(logger, command.EventName, started);
        return started;
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "消息事件[{EventName}]启动流程 {Count} 个实例")]
        public static partial void LogInformation1(ILogger logger, string eventName, int count);

    }
}

/// <summary>
/// 定时扫描 Handler：回收过期租约 → 取到期行 → 逐行抢占 → 独立事务触发。
/// 单行失败只登记重试（超过上限置 DEAD），不阻断整批，也不会把半截写入提交到库里。
/// </summary>
public sealed partial class ScanEventTimersCommandHandler(IFlowEngineRepository repository, IMediator mediator,
    TimeProvider timeProvider, ILogger<ScanEventTimersCommandHandler> logger)
    : ICommandHandler<ScanEventTimersCommand, int>
{
    /// <summary>未显式配置 max_retry_count 时的默认重试上限</summary>
    private const int DefaultMaxRetryCount = 5;

    public async ValueTask<int> Handle(ScanEventTimersCommand command, CancellationToken cancellationToken)
    {
        var limit = command.Limit is > 0 and <= 500 ? command.Limit : 50;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var released = await repository.ReleaseExpiredEventLocksAsync(now, cancellationToken);
        var waits = await repository.GetDueEventWaitsAsync(now, limit, cancellationToken);
        var fired = 0;
        var failed = 0;
        foreach (var wait in waits)
        {
            // 抢占成功才处理：多实例并发扫描同一条到期行时只有一方继续
            if (!await repository.TryLockEventWaitAsync(wait.Id, EventWaitLock.Owner(),
                    now.AddMinutes(EventWaitLock.LeaseMinutes), cancellationToken))
            {
                continue;
            }

            try
            {
                if (await mediator.Send(new FireDueEventCommand(wait.Id, EventWaitLock.Owner()), cancellationToken))
                {
                    fired++;
                }
            }
            catch (Exception ex)
            {
                failed++;
                await MarkFailureAsync(wait.Id, ex, cancellationToken);
            }
        }

        if ((waits.Count > 0 || released > 0 || failed > 0) && logger.IsEnabled(LogLevel.Information))
        {
            var retryPending = await repository.CountEventWaitsAsync(
                WorkflowEventWaitStatus.Retry, cancellationToken);
            var dead = await repository.CountEventWaitsAsync(
                WorkflowEventWaitStatus.Dead, cancellationToken);
            Log.LogInformation2(logger, waits.Count, fired, failed, released, retryPending, dead);
        }
        return fired;
    }

    /// <summary>失败登记（独立于已回滚的业务事务）：累加重试次数，超过上限置 DEAD 并留档错误摘要</summary>
    private async Task MarkFailureAsync(long eventWaitId, Exception exception, CancellationToken ct)
    {
        var wait = await repository.GetEventWaitAsync(eventWaitId, ct);
        if (wait is null)
        {
            return;
        }

        wait.RetryCount = (wait.RetryCount ?? 0) + 1;
        wait.LastError = exception.Message.Length > 500 ? exception.Message[..500] : exception.Message;
        wait.LockOwner = null;
        wait.LockUntil = null;
        var maxRetry = wait.MaxRetryCount ?? DefaultMaxRetryCount;
        if (wait.RetryCount >= maxRetry)
        {
            wait.Status = WorkflowEventWaitStatus.Dead;
            wait.NextTriggerAt = null;
            wait.RetryAt = null;
            Log.LogError3(logger, exception, wait.Id, wait.EventType, wait.RetryCount);
        }
        else
        {
            wait.Status = WorkflowEventWaitStatus.Retry;
            wait.RetryAt = timeProvider.GetUtcNow().UtcDateTime.AddMinutes(5);
            Log.LogWarning4(logger, exception, wait.Id, wait.EventType, wait.RetryCount);
        }
        await repository.UpdateEventWaitAsync(wait, ct);
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "定时事件扫描：候选={Candidate} 触发={Fired} 失败={Failed} 回收租约={Released} 重试堆积={RetryPending} 已死={Dead}")]
        public static partial void LogInformation2(ILogger logger, int candidate, int fired, int failed, int released, int retryPending, int dead);

        [LoggerMessage(Level = LogLevel.Error, Message = "定时事件重试超上限置为已死：waitId={WaitId} eventType={EventType} retryCount={RetryCount}")]
        public static partial void LogError3(ILogger logger, Exception exception, long waitId, string eventType, int? retryCount);

        [LoggerMessage(Level = LogLevel.Warning, Message = "定时事件处理失败待重试：waitId={WaitId} eventType={EventType} retryCount={RetryCount}")]
        public static partial void LogWarning4(ILogger logger, Exception exception, long waitId, string eventType, int? retryCount);

    }
}

/// <summary>触发单条已抢占的等待行 Handler（持锁校验 → 调引擎 → 成功后清零重试计数）</summary>
public sealed class FireDueEventCommandHandler(IFlowEngineRepository repository, WorkflowEngine engine)
    : ICommandHandler<FireDueEventCommand, bool>
{
    public async ValueTask<bool> Handle(FireDueEventCommand command, CancellationToken cancellationToken)
    {
        var wait = await repository.GetEventWaitAsync(command.EventWaitId, cancellationToken)
                   ?? throw new DomainException("事件等待记录不存在!");
        if (wait.Status != WorkflowEventWaitStatus.Running || wait.LockOwner != command.LockOwner)
        {
            // 租约已被回收或被其它节点接管：本次不再处理，等待下一轮
            return false;
        }

        var triggered = wait.EventType == WorkflowEventType.TimerStart
            ? await engine.TryStartFromWaitAsync(wait.Id, null, null, advanceWait: true, ct: cancellationToken) is not null
            : await engine.FireEventAsync(wait.Id, null, cancellationToken);

        if (triggered && wait.RetryCount is > 0)
        {
            var fresh = await repository.GetEventWaitAsync(wait.Id, cancellationToken);
            if (fresh is not null)
            {
                fresh.RetryCount = 0;
                await repository.UpdateEventWaitAsync(fresh, cancellationToken);
            }
        }
        return triggered;
    }
}

/// <summary>手动补发 Handler（不推进等待行；定时启动与消息启动订阅均可用）</summary>
public sealed class TriggerTimerStartCommandHandler(WorkflowEngine engine)
    : ICommandHandler<TriggerTimerStartCommand, long>
{
    public async ValueTask<long> Handle(TriggerTimerStartCommand command, CancellationToken cancellationToken)
    {
        if (command.Body.WaitId is not { } waitId)
        {
            throw new DomainException("事件等待记录主键不能为空");
        }

        var instanceId = await engine.TryStartFromWaitAsync(waitId, command.Body.BusinessId,
            command.Body.Variables, advanceWait: false, ct: cancellationToken);
        return instanceId ?? throw new DomainException("启动事件未产生实例，请检查等待记录");
    }
}

/// <summary>复活 Handler</summary>
public sealed class ReviveEventWaitCommandHandler(WorkflowEngine engine)
    : ICommandHandler<ReviveEventWaitCommand, bool>
{
    public async ValueTask<bool> Handle(ReviveEventWaitCommand command, CancellationToken cancellationToken)
        => await engine.ReviveEventAsync(command.Id, cancellationToken);
}

/// <summary>等待行抢占标识（机器名:进程号，长度受 lock_owner 列限制）</summary>
internal static class EventWaitLock
{
    /// <summary>抢占租约时长（分钟）：进程崩溃后由扫描侧回收</summary>
    public const int LeaseMinutes = 5;

    private static readonly string OwnerText = BuildOwner();

    /// <summary>当前进程的抢占标识</summary>
    public static string Owner() => OwnerText;

    private static string BuildOwner()
    {
        var text = $"{Environment.MachineName}:{Environment.ProcessId}";
        return text.Length > 64 ? text[..64] : text;
    }
}
