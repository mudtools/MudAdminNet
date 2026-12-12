namespace MudAdmin.Platform.Scheduling.Composition;

/// <summary>
/// 一个「调度执行端切片」的描述（合并执行端专用）：
/// <paramref name="SectionName"/> 是承载该切片调度参数的配置节名（如 <c>Scheduling</c> / <c>SchedulingAi</c>），
/// <paramref name="JobsSection"/> 是任务清单所在节（如 <c>SchedulingSlices:Job</c>，绑定其 <c>Jobs</c> 数组），
/// <paramref name="ExecutorAssemblies"/> 是该切片专属的执行器程序集（用于构建全局注册表与切片归属判定）。
/// <para>
/// 其余调度参数（SchedulerName / TablePrefix / InstanceId / InstanceRole）从 <paramref name="SectionName"/> 绑定，
/// 任务清单从 <paramref name="JobsSection"/> 绑定：清单只在 <c>appsettings.Shared.json</c> 声明一次，
/// 宿主只声明"用哪个切片"，杜绝三个执行端各抄一份导致的漂移（docs/需求说明-01-系统基础设施.md FR-2.5）。
/// </para>
/// <para>
/// 合并只是把「两个执行端」放进一个进程，「调度器拓扑」仍是两套——对管理端镜像/聚合/运维页零感知
/// （docs/需求说明-01-系统基础设施.md §9.5.3）。
/// </para>
/// </summary>
public sealed record JobSchedulerRuntime(
    string SectionName,
    string JobsSection,
    IReadOnlyList<Assembly> ExecutorAssemblies);
