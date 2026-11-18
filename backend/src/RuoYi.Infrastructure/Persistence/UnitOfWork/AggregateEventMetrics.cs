using System.Diagnostics.Metrics;

namespace RuoYi.Infrastructure.Persistence.UnitOfWork;

/// <summary>
/// 聚合事件链路指标（aggregate-event-registry-plan §7）：Meter 名与指标名保持稳定，
/// 便于监控侧观察"有写入但零登记""发件箱积压/派发失败""回滚丢弃"等异常模式。
/// 计数为进程级累计值，由 OpenTelemetry/监控采集端按间隔拉取。
/// </summary>
internal static class AggregateEventMetrics
{
    public const string MeterName = "RuoYi.Persistence";

    private static readonly Meter Meter = new(MeterName);
    private static readonly Counter<long> Tracked = Meter.CreateCounter<long>(
        "ruoyi.aggregate_events.tracked", "count", "经 MarkSaved 登记的聚合数");
    private static readonly Counter<long> Discarded = Meter.CreateCounter<long>(
        "ruoyi.aggregate_events.discarded", "count", "回滚或析构时丢弃的已登记聚合数");
    private static readonly Counter<long> OutboxEnqueued = Meter.CreateCounter<long>(
        "ruoyi.outbox.enqueued", "count", "写入发件箱的领域事件数");
    private static readonly Counter<long> OutboxPublished = Meter.CreateCounter<long>(
        "ruoyi.outbox.published", "count", "发件箱事件成功派发数");
    private static readonly Counter<long> OutboxFailed = Meter.CreateCounter<long>(
        "ruoyi.outbox.failed", "count", "发件箱事件派发失败数（保留待重试）");

    public static void OnTracked() => Tracked.Add(1);

    public static void OnOutboxEnqueued(int count) => OutboxEnqueued.Add(count);

    public static void OnOutboxPublished() => OutboxPublished.Add(1);

    public static void OnOutboxFailed() => OutboxFailed.Add(1);

    public static void OnDiscarded(int count) => Discarded.Add(count);
}
