using System.Diagnostics;
using System.Diagnostics.Metrics;

using MudAdmin.SharedKernel.Diagnostics;

namespace MudAdmin.Modules.Workflow.Application.Observability;

/// <summary>
/// 工作流可观测入口：ActivitySource/Meter 名统一取自 <see cref="WorkflowTelemetryNames"/>，
/// 由基础设施 <c>AddMudAdminObservability</c> 订阅。指标只记计数与耗时，不携带业务字段值。
/// </summary>
public static class WorkflowTelemetry
{
    /// <summary>链路追踪源（发起 / 办理 / 触发器发起）</summary>
    public static readonly ActivitySource ActivitySource = new(WorkflowTelemetryNames.ActivitySourceName, "1.0.0");

    private static readonly Meter Meter = new(WorkflowTelemetryNames.MeterName, "1.0.0");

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

    /// <summary>记录实例结束（状态标签 + 耗时）；缺少创建时间时只记计数</summary>
    public static void RecordInstanceFinished(string status, DateTime? createdAt)
    {
        var tag = new KeyValuePair<string, object?>("status", status);
        InstancesFinished.Add(1, tag);
        if (createdAt is { } created)
        {
            var elapsed = (DateTime.UtcNow - created).TotalMilliseconds;
            if (elapsed >= 0)
            {
                InstanceDuration.Record(elapsed, tag);
            }
        }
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

    /// <summary>记录触发器发起（来源/结果标签）</summary>
    public static void RecordTriggerFired(string sourceType, bool success)
        => TriggersFired.Add(1,
            new KeyValuePair<string, object?>("source", sourceType),
            new KeyValuePair<string, object?>("result", success ? "success" : "failed"));

    /// <summary>标记当前链路失败（不吞异常，仅补标签）</summary>
    public static void MarkFailed(Activity? activity, string reason)
    {
        activity?.SetStatus(ActivityStatusCode.Error, reason);
    }
}
