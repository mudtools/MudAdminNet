using System.Diagnostics;
using System.Diagnostics.Metrics;

using MudAdmin.SharedKernel.Diagnostics;

namespace MudAdmin.Modules.Workflow.Application.Observability;

/// <summary>
/// 工作流可观测入口：ActivitySource/Meter 名统一取自 <see cref="TelemetryNames"/>，
/// 由基础设施 <c>AddMudAdminObservability</c> 按注册表订阅。指标只记计数与耗时，不携带业务字段值。
/// </summary>
public static class WorkflowTelemetry
{
    /// <summary>链路追踪源（发起 / 办理 / 触发器发起）</summary>
    public static readonly ActivitySource ActivitySource = new(TelemetryNames.WorkflowActivitySource, "1.0.0");

    private static readonly Meter Meter = new(TelemetryNames.WorkflowMeter, "1.0.0");

    private static readonly Counter<long> InstancesStarted = Meter.CreateCounter<long>(
        "workflow.instances.started", unit: "{instance}", description: "流程实例发起次数");

    private static readonly Counter<long> InstancesFinished = Meter.CreateCounter<long>(
        "workflow.instances.finished", unit: "{instance}", description: "流程实例结束次数");

    private static readonly Histogram<double> InstanceDuration = Meter.CreateHistogram<double>(
        "workflow.instance.duration", unit: "ms", description: "流程实例发起至结束耗时");

    private static readonly Counter<long> TasksCreated = Meter.CreateCounter<long>(
        "workflow.tasks.created", unit: "{task}", description: "生成待办数");

    private static readonly Counter<long> TasksCompleted = Meter.CreateCounter<long>(
        "workflow.tasks.completed", unit: "{task}", description: "关闭待办数");

    private static readonly Counter<long> AutoPassed = Meter.CreateCounter<long>(
        "workflow.tasks.auto_passed", unit: "{task}", description: "自动通过待办数");

    private static readonly Counter<long> TriggersFired = Meter.CreateCounter<long>(
        "workflow.triggers.fired", unit: "{trigger}", description: "触发器发起次数");

    /// <summary>耗时样本被丢弃的次数（创建时间晚于结束时间，通常为校时回拨或脏数据）</summary>
    private static readonly Counter<long> InstanceDurationDropped = Meter.CreateCounter<long>(
        "workflow.instance.duration.dropped", unit: "{sample}", description: "因结束时间早于创建时间被丢弃的耗时样本数");

    /// <summary>定义级表单绑定降级次数（结构不完整的定义在读侧投影为未绑定）</summary>
    private static readonly Counter<long> BindingFallbacks = Meter.CreateCounter<long>(
        "workflow.definition.binding_fallback", unit: "{definition}", description: "定义级表单绑定降级为未绑定的次数");

    /// <summary>开启引擎链路（未订阅时返回 null，调用侧无需判空）</summary>
    public static Activity? StartActivity(string name, string? businessId = null)
    {
        var activity = ActivitySource.StartActivity(name, ActivityKind.Internal);
        if (activity is not null && !string.IsNullOrWhiteSpace(businessId))
        {
            activity.SetTag("workflow.business_id", businessId);
        }
        return activity;
    }

    /// <summary>记录实例发起</summary>
    public static void RecordInstanceStarted()
        => InstancesStarted.Add(1);

    /// <summary>
    /// 记录实例结束（状态标签 + 耗时）；缺少创建时间时只记计数。
    /// 时钟由调用方注入（BCL <see cref="TimeProvider"/>），禁止在本类内取系统墙钟：
    /// 单测可固定时间，且校时回拨导致的负样本会计入丢弃计数器而不是静默消失。
    /// </summary>
    public static void RecordInstanceFinished(string status, DateTime? createdAt, DateTime nowUtc)
    {
        var tag = new KeyValuePair<string, object?>("status", status);
        InstancesFinished.Add(1, tag);
        if (createdAt is not { } created)
        {
            return;
        }

        if (!TryComputeElapsedMilliseconds(created, nowUtc, out var elapsed))
        {
            InstanceDurationDropped.Add(1);
            return;
        }
        InstanceDuration.Record(elapsed, tag);
    }

    /// <summary>
    /// 耗时换算（单测可见以便固定时钟）：结束时间早于创建时间时返回 <c>false</c>，
    /// 由调用方计入丢弃计数而不是静默跳过。
    /// </summary>
    internal static bool TryComputeElapsedMilliseconds(DateTime createdAt, DateTime nowUtc, out double elapsedMs)
    {
        elapsedMs = (nowUtc - createdAt).TotalMilliseconds;
        return elapsedMs >= 0;
    }

    /// <summary>记录生成待办</summary>
    public static void RecordTasksCreated(int count)
    {
        if (count > 0)
        {
            TasksCreated.Add(count);
        }
    }

    /// <summary>记录关闭待办（含自动通过数）</summary>
    public static void RecordTasksCompleted(int count, int autoPassed)
    {
        if (count <= 0)
        {
            return;
        }
        TasksCompleted.Add(count);
        if (autoPassed > 0)
        {
            AutoPassed.Add(autoPassed);
        }
    }

    /// <summary>记录定义级表单绑定降级（结构不完整的草稿定义在读侧被投影为未绑定）</summary>
    public static void RecordBindingFallback()
        => BindingFallbacks.Add(1);

    /// <summary>记录触发器发起（来源/结果标签）</summary>
    public static void RecordTriggerFired(string sourceType, bool success)
        => TriggersFired.Add(1,
            new KeyValuePair<string, object?>("source", sourceType),
            new KeyValuePair<string, object?>("result", success ? "success" : "failed"));

    /// <summary>按显式原因标记当前链路失败（不吞异常，仅补状态）。</summary>
    public static void MarkFailed(Activity? activity, string reason)
    {
        activity?.SetStatus(ActivityStatusCode.Error, reason);
    }

    /// <summary>
    /// 异常边界统一入口：用户/宿主主动取消（<c>OperationCanceledException</c> 且令牌已请求取消）
    /// 属正常控制流不标 Error，其余异常以类型名标记后由调用方原样抛出。
    /// </summary>
    public static void MarkFailed(Activity? activity, Exception exception, CancellationToken ct)
    {
        if (exception is OperationCanceledException && ct.IsCancellationRequested)
        {
            return;
        }
        MarkFailed(activity, exception.GetType().Name);
    }
}
