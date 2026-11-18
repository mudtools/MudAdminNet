using RuoYi.Api.Contracts.Scheduling;
namespace RuoYi.Api.Contracts.Scheduling;

/// <summary>
/// 执行器元数据（对应源端 SnailJob @JobExecutor 注解）：
/// 标记调度执行器类（宿主侧基类实现 Quartz IJob），name 与源端 @JobExecutor(name) 对齐。
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class JobExecutorAttribute(string name) : Attribute
{
    /// <summary>执行器名（JobKey.Name 与管理 API 的 name 参数）</summary>
    public string Name { get; } = name;

    /// <summary>执行器分组（默认 ruoyi）</summary>
    public string Group { get; set; } = "ruoyi";

    /// <summary>任务说明（展示用）</summary>
    public string? Description { get; set; }
}