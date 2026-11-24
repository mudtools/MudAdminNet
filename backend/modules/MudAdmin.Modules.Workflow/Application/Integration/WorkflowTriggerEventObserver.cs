using Microsoft.Extensions.Logging;

using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.Workflow.Application.Integration;

/// <summary>
/// 领域事件观察消费者：发件箱每条事件派发完成后由 <see cref="WorkflowTriggerDispatcher"/> 匹配并触发 EVENT 触发器。
/// 发件箱层已按 message_id 做 Inbox 幂等，本处理器内部再按触发器幂等键收敛，双重保证不重复发起。
/// 观察通知不是发件箱投递契约方：单个触发器失败只记录告警，不影响原事件的投递状态。
/// </summary>
public sealed partial class WorkflowTriggerEventObserver(
    WorkflowTriggerDispatcher dispatcher,
    ILogger<WorkflowTriggerEventObserver> logger) : INotificationHandler<DomainEventObserved>
{
    public async ValueTask Handle(DomainEventObserved notification, CancellationToken cancellationToken)
    {
        try
        {
            var fired = await dispatcher.DispatchEventAsync(notification, cancellationToken);
            if (fired > 0)
            {
                Log.LogInformation1(logger, notification.EventName, fired);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 兜底：观察链路异常不得回抛给发件箱（否则整行进入退避重试，其他订阅者重复执行）
            Log.LogWarning2(logger, ex, notification.EventName, notification.OutboxId);
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "事件 {EventName} 触发 {Count} 个流程实例")]
        public static partial void LogInformation1(ILogger logger, string eventName, int count);

        [LoggerMessage(Level = LogLevel.Warning, Message = "事件观察处理失败：{EventName} #{OutboxId}")]
        public static partial void LogWarning2(ILogger logger, Exception exception, string eventName, long outboxId);
    }
}
