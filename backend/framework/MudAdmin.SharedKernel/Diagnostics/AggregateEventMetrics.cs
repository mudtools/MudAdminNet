using System.Diagnostics.Metrics;

namespace MudAdmin.SharedKernel.Diagnostics;

/// <summary>
/// 聚合事件链路指标（aggregate-event-registry-plan §7）：Meter 名与指标名保持稳定，
/// 便于监控侧观察"有写入但零登记""发件箱积压/派发失败""回滚丢弃"等异常模式。
/// 计数为进程级累计值，由 OpenTelemetry/监控采集端按间隔拉取。
/// </summary>
public static class AggregateEventMetrics
{
    public const string MeterName = "MudAdmin.Persistence";

    private static readonly Meter Meter = new(MeterName);
    private static readonly Counter<long> Tracked = Meter.CreateCounter<long>(
        "mudadmin.aggregate_events.tracked", "count", "经 MarkSaved 登记的聚合数");
    private static readonly Counter<long> Discarded = Meter.CreateCounter<long>(
        "mudadmin.aggregate_events.discarded", "count", "回滚或析构时丢弃的已登记聚合数");
    private static readonly Counter<long> OutboxEnqueued = Meter.CreateCounter<long>(
        "mudadmin.outbox.enqueued", "count", "写入发件箱的领域事件数");
    private static readonly Counter<long> OutboxPublished = Meter.CreateCounter<long>(
        "mudadmin.outbox.published", "count", "发件箱事件成功派发数");
    private static readonly Counter<long> OutboxFailed = Meter.CreateCounter<long>(
        "mudadmin.outbox.failed", "count", "发件箱事件派发失败数（保留待重试）");
    private static readonly Counter<long> OutboxDead = Meter.CreateCounter<long>(
        "mudadmin.outbox.dead", "count", "发件箱死信数（不可反序列化或重试超限）");
    private static readonly Counter<long> OutboxConsumerSkipped = Meter.CreateCounter<long>(
        "mudadmin.outbox.consumer_skipped", "count", "Inbox 命中重复而跳过的处理器次数");
    private static long _outboxPending;
    private static readonly ObservableGauge<long> OutboxPending = Meter.CreateObservableGauge(
        "mudadmin.outbox.pending", () => Interlocked.Read(ref _outboxPending), "count", "当前待派发事件数（中继每轮刷新）");

    public static void OnTracked() => Tracked.Add(1);

    public static void OnOutboxEnqueued(int count) => OutboxEnqueued.Add(count);

    public static void OnOutboxPublished() => OutboxPublished.Add(1);

    public static void OnOutboxFailed() => OutboxFailed.Add(1);

    public static void OnOutboxDead() => OutboxDead.Add(1);

    public static void OnOutboxConsumerSkipped() => OutboxConsumerSkipped.Add(1);

    public static void OnOutboxPending(long count) => Interlocked.Exchange(ref _outboxPending, count);

    public static void OnDiscarded(int count) => Discarded.Add(count);
}
