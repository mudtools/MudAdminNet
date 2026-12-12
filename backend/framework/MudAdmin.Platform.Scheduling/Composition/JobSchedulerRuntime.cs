namespace MudAdmin.Platform.Scheduling.Composition;

/// <summary>
/// 一个「调度执行端切片」的描述（合并执行端专用）：
/// <paramref name="SectionName"/> 是承载该切片调度参数的配置节名（如 <c>Scheduling</c> / <c>SchedulingAi</c>），
/// <paramref name="ExecutorAssemblies"/> 是该切片专属的执行器程序集（用于构建全局注册表与切片归属判定）。
/// <para>
/// 其余调度参数（SchedulerName / TablePrefix / InstanceId / InstanceRole / Jobs）统一从对应配置节绑定，
/// 使同一进程内可以并存多套物理隔离的具名调度器（docs/需求说明-01-系统基础设施.md §9.5.3）。
/// 合并只是把「两个执行端」放进一个进程，「调度器拓扑」仍是两套——对管理端镜像/聚合/运维页零感知。
/// </para>
/// </summary>
public sealed record JobSchedulerRuntime(
    string SectionName,
    IReadOnlyList<Assembly> ExecutorAssemblies);