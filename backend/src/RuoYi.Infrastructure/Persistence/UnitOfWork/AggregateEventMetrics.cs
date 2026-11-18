using System.Diagnostics.Metrics;

namespace RuoYi.Infrastructure.Persistence.UnitOfWork;

/// <summary>
/// 聚合事件链路指标（aggregate-event-registry-plan §7）：Meter 名与指标名保持稳定，
/// 便于监控侧观察"有写入但零登记""派发失败""回滚丢弃"等异常模式。
/// 计数为进程级累计值，由 OpenTelemetry/监控采集端按间隔拉取。
/// </summary>
internal static class AggregateEventMetrics
{
    public const string MeterName = "RuoYi.Persistence";

    private static readonly Meter Meter = new(MeterName);
    private static readonly Counter<long> Tracked = Meter.CreateCounter<long>(
        "ruoyi.aggregate_events.tracked", "count", "经 MarkSaved 登记的聚合数");
    private static readonly Counter<long> Dispatched = Meter.CreateCounter<long>(
        "ruoyi.aggregate_events.dispatched", "count", "根提交后成功派发的领域事件数");
    private static readonly Counter<long> DispatchFailed = Meter.CreateCounter<long>(
        "ruoyi.aggregate_events.dispatch_failed", "count", "领域事件派发失败数（已提交数据不受影响）");
    private static readonly Counter<long> Discarded = Meter.CreateCounter<long>(
        "ruoyi.aggregate_events.discarded", "count", "回滚或析构时丢弃的已登记聚合数");

    public static void OnTracked() => Tracked.Add(1);

    public static void OnDispatched() => Dispatched.Add(1);

    public static void OnDispatchFailed() => DispatchFailed.Add(1);

    public static void OnDiscarded(int count) => Discarded.Add(count);
}
