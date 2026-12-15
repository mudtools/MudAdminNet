namespace MudAdmin.SharedKernel.Constants;

/// <summary>
/// 调度分组常量：生产任务统一 <see cref="DefaultGroup"/>；
/// Demo 模块的示例执行器使用独立 <see cref="DemoGroup"/>，便于调度中心分块展示、
/// 整组暂停/恢复，避免示例任务与生产任务混在同一分组里干扰运维判断。
/// </summary>
public static class SchedulingConstants
{
    /// <summary>默认（生产）任务分组</summary>
    public const string DefaultGroup = "mudadmin";

    /// <summary>示例任务分组（Demo 模块演示执行器专用；无默认触发器，仅手动触发）</summary>
    public const string DemoGroup = "demo";

    /// <summary>自定义定时任务分组（执行端同步器独占收敛，系统引导对账跳过本组）</summary>
    public const string CustomGroup = "custom";

    /// <summary>自定义任务 JobKey 前缀（JobKey.Name = custom-{JobId}）</summary>
    public const string CustomJobKeyPrefix = "custom-";

    /// <summary>判断 JobKey.Name 是否属于自定义任务（孤儿清理与列表归并共用）</summary>
    public static bool IsCustomJobKey(string? jobKeyName)
        => !string.IsNullOrEmpty(jobKeyName)
           && jobKeyName.StartsWith(CustomJobKeyPrefix, StringComparison.Ordinal);
}
