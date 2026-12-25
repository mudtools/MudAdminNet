using Microsoft.Extensions.Logging;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Events;
using MudAdmin.Modules.Demo.Domain;
using MudAdmin.SharedKernel.Attributes;

namespace MudAdmin.Modules.Demo.Notifications;

/// <summary>
/// 领域事件消费者样板：测试单表值变更 → 发布 Contracts 集成事件 <see cref="OperLogEvent"/>，
/// 由系统侧 OperLogNotificationHandler 落库 sys_oper_log（模块禁止直写他模块表）。
/// 链路：聚合行为 raise → 工作单元提交后 publish → 本 Handler 转集成事件 → 系统侧落库。
/// 说明：HTTP 入口的操作日志由中间件统一采集；本 Handler 同时服务非 HTTP 场景（后台任务/消息消费）。
/// </summary>
[InboxHandler("Demo.ValueChanged.v1")]
public sealed partial class TestDemoValueChangedNotificationHandler(
    IPublisher publisher,
    ILogger<TestDemoValueChangedNotificationHandler> logger) : INotificationHandler<TestDemoValueChangedEvent>
{
    public async ValueTask Handle(TestDemoValueChangedEvent notification, CancellationToken cancellationToken)
    {
        var ambient = CurrentUserAmbient.Current;
        Log.LogInformation1(logger, notification.Id, notification.OldValue, notification.NewValue);

        await publisher.Publish(new OperLogEvent(
            Title: "测试单表",
            BusinessType: 2,
            Method: nameof(TestDemoValueChangedEvent),
            RequestMethod: "DOMAIN",
            OperatorType: 1,
            OperName: ambient?.Username ?? "system",
            UserId: ambient?.UserId,
            DeptId: ambient?.DeptId,
            DeptName: null,
            ClientKey: null,
            DeviceType: null,
            Browser: null,
            Os: null,
            OperUrl: null,
            OperIp: null,
            OperLocation: null,
            OperParam: $"old={notification.OldValue};new={notification.NewValue}",
            JsonResult: null,
            Status: 0,
            ErrorMsg: null,
            OperTime: notification.OccurredOn.ToLocalTime(),
            CostTime: 0), cancellationToken);
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "测试单表值变更：id={Id} old={OldValue} new={NewValue}")]
        public static partial void LogInformation1(ILogger logger, long id, string? oldValue, string? newValue);

    }
}