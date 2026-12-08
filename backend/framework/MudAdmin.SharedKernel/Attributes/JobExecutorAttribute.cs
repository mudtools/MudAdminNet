using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.SharedKernel.Attributes;

/// <summary>
/// 执行器元数据（对应源端 SnailJob @JobExecutor 注解）：
/// 标记调度执行器类（宿主侧基类实现 Quartz IJob），name 与源端 @JobExecutor(name) 对齐。
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class JobExecutorAttribute(string name) : Attribute
{
    /// <summary>执行器名（JobKey.Name 与管理 API 的 name 参数）</summary>
    public string Name { get; } = name;

    /// <summary>执行器分组（默认生产分组；Demo 演示执行器用 <see cref="SchedulingConstants.DemoGroup"/>）</summary>
    public string Group { get; set; } = SchedulingConstants.DefaultGroup;

    /// <summary>任务说明（展示用）</summary>
    public string? Description { get; set; }

    /// <summary>默认最大重试次数（-1 = 未声明，回退 <c>JobRetryDefaults</c>；0 表示不重试）</summary>
    public int MaxRetryTimes { get; set; } = -1;

    /// <summary>默认重试间隔秒数（-1 = 未声明，回退 <c>JobRetryDefaults</c>）</summary>
    public int RetryInterval { get; set; } = -1;
}