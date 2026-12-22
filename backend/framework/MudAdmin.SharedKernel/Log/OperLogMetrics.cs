using System.Diagnostics.Metrics;

namespace MudAdmin.SharedKernel.Log;

/// <summary>
/// 操作日志链路指标（Meter 名复用 <c>MudAdmin</c>，已被 ObservabilityExtensions 订阅，无需新增订阅项）：
/// 写入/失败/丢弃/推断/清理都可观测，避免"日志表写着写着不写了"无人发现。
/// 计数为进程级累计值，由 OTel/监控采集端按间隔拉取。
/// </summary>
public static class OperLogMetrics
{
    /// <summary>Meter 名（统一取自 TelemetryNames 注册表）</summary>
    public const string MeterName = Diagnostics.TelemetryNames.PlatformMeter;

    private static readonly Meter Meter = new(MeterName);

    private static readonly Counter<long> Written = Meter.CreateCounter<long>(
        "mudadmin.operlog.written", "count", "操作日志成功落库条数");

    private static readonly Counter<long> WriteFailed = Meter.CreateCounter<long>(
        "mudadmin.operlog.write_failed", "count", "操作日志落库失败条数（按原因分组）");

    private static readonly Counter<long> PublishedFailed = Meter.CreateCounter<long>(
        "mudadmin.operlog.published_failed", "count", "操作日志事件发布阶段失败次数");

    private static readonly Counter<long> Inferred = Meter.CreateCounter<long>(
        "mudadmin.operlog.inferred", "count", "业务类型走推断兜底的条数（漏标探测）");

    private static readonly Counter<long> Skipped = Meter.CreateCounter<long>(
        "mudadmin.operlog.skipped", "count", "判定为查询请求或非文本响应而未采集的次数（按原因分组）");

    private static readonly Counter<long> Cleaned = Meter.CreateCounter<long>(
        "mudadmin.operlog.cleaned", "count", "清理任务删除的超期日志条数");

    public static void OnWritten() => Written.Add(1);

    public static void OnWriteFailed(string reason) => WriteFailed.Add(1, new KeyValuePair<string, object?>("reason", reason));

    public static void OnPublishedFailed() => PublishedFailed.Add(1);

    public static void OnInferred() => Inferred.Add(1);

    public static void OnSkipped(string reason) => Skipped.Add(1, new KeyValuePair<string, object?>("reason", reason));

    public static void OnCleaned(int count) => Cleaned.Add(count);
}
