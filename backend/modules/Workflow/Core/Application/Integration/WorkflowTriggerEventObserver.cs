using Microsoft.Extensions.Logging;

using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.Workflow.Application.Integration;

/// <summary>
/// 领域事件观察消费者：每个匹配触发器先持久化投递快照，执行失败由独立扫描恢复。
/// 持久化入队失败必须抛回发件箱，避免原事件被标记完成后永久丢失；已写入的投递靠唯一键幂等。
/// </summary>
[InboxHandler("Workflow.DomainEventObserved.v1")]
public sealed partial class WorkflowTriggerEventObserver(
    WorkflowTriggerDispatcher dispatcher,
    ILogger<WorkflowTriggerEventObserver> logger) : INotificationHandler<DomainEventObserved>
{
    public async ValueTask Handle(DomainEventObserved notification, CancellationToken cancellationToken)
    {
        var fired = await dispatcher.DispatchEventAsync(notification, cancellationToken);
        if (fired > 0)
        {
            Log.LogInformation1(logger, notification.EventName, fired);
        }
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "事件 {EventName} 持久化 {Count} 个触发器投递")]
        public static partial void LogInformation1(ILogger logger, string eventName, int count);
    }
}
