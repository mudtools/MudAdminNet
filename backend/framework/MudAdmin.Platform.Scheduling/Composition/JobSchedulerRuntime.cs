namespace MudAdmin.Platform.Scheduling.Composition;

/// <summary>
/// 调度执行端切片（合并执行端专用）：<paramref name="SectionName"/> 为调度参数配置节名
/// （<c>Scheduling</c>/<c>SchedulingAi</c>），<paramref name="JobsSection"/> 为任务清单节
/// （其 <c>Jobs</c> 数组），<paramref name="ExecutorAssemblies"/> 为切片专属执行器程序集。
/// SchedulerName/TablePrefix/InstanceId/InstanceRole 从 SectionName 绑定；任务清单只在
/// <c>appsettings.Shared.json</c> 声明一次，宿主只声明用哪个切片，杜绝三端各抄一份漂移。
/// 合并只是两执行端同进程，调度器拓扑仍是两套，对管理端镜像/聚合/运维页零感知。
/// </summary>
public sealed record JobSchedulerRuntime(
    string SectionName,
    string JobsSection,
    IReadOnlyList<Assembly> ExecutorAssemblies);
