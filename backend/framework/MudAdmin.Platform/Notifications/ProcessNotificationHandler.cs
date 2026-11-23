using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Events;
using MudAdmin.Persistence.FreeSql.Persistence.Inbox;

namespace MudAdmin.Platform.Notifications;

/// <summary>
/// 工作流事件占位消费者（warm-flow 尚未迁移，docs §5.6 最后实施）。
/// 过渡期只输出结构化日志供双跑期排查，工作流模块落地后替换为流程状态回写。
/// 保留 Handler 的理由：事件契约已对外承诺，缺失消费者会产生编译期 MSG0005 告警且丢失双跑观测能力。
/// </summary>
[SkipInbox] // 纯日志处理器：重复投递无副作用，无需收件箱事务
public sealed partial class ProcessNotificationHandler(ILogger<ProcessNotificationHandler> logger)
    : INotificationHandler<ProcessEvent>
{
    private readonly ILogger<ProcessNotificationHandler> _logger = logger;

    [LoggerMessage(Level = LogLevel.Information, Message = "工作流事件（待迁移，仅记录）：instance={InstanceId} flow={FlowCode} node={NodeCode} status={FlowStatus} message={Message}")]
    private partial void LogFlow(long instanceId, string flowCode, string nodeCode, string flowStatus, string? message);

    public ValueTask Handle(ProcessEvent notification, CancellationToken cancellationToken)
    {
        LogFlow(notification.InstanceId,
            notification.FlowCode,
            notification.NodeCode,
            notification.FlowStatus,
            notification.Message);
        return ValueTask.CompletedTask;
    }
}
