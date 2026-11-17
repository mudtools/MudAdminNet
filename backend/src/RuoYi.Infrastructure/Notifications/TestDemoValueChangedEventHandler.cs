using FreeSql;
using Mediator;
using Microsoft.Extensions.Logging;
using RuoYi.Domain.Demo;
using RuoYi.Domain.System;
using RuoYi.Infrastructure.Identity;

namespace RuoYi.Infrastructure.Notifications;

/// <summary>
/// 领域事件消费者样板：测试单表值变更 → 写审计记录（sys_oper_log）。
/// 链路：聚合行为 raise → 工作单元提交后 publish → 本 Handler 落库。
/// 说明：HTTP 入口的操作日志由后续中间件统一采集；本 Handler 同时服务非 HTTP 场景（后台任务/消息消费）。
/// </summary>
public sealed class TestDemoValueChangedEventHandler(
    IFreeSql fsql,
    ILogger<TestDemoValueChangedEventHandler> logger) : INotificationHandler<TestDemoValueChangedEvent>
{
    public async ValueTask Handle(TestDemoValueChangedEvent notification, CancellationToken cancellationToken)
    {
        var ambient = CurrentUserAccessor.AmbientUser;
        logger.LogInformation("测试单表值变更：id={Id} old={OldValue} new={NewValue}",
            notification.Id, notification.OldValue, notification.NewValue);

        await fsql.Insert(new SysOperLog
        {
            Title = "测试单表",
            BusinessType = 2,
            Method = nameof(TestDemoValueChangedEvent),
            RequestMethod = "DOMAIN",
            OperatorType = 1,
            OperName = ambient?.Username ?? "system",
            UserId = ambient?.UserId,
            DeptId = ambient?.DeptId,
            OperParam = $"old={notification.OldValue};new={notification.NewValue}",
            Status = 0,
            OperTime = notification.OccurredOn.ToLocalTime(),
            CostTime = 0
        }).ExecuteAffrowsAsync(cancellationToken);
    }
}
