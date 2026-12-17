using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.SharedKernel.Attributes;

/// <summary>
/// 执行器元数据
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

    /// <summary>是否允许在调度中心基于该执行器创建自定义定时任务（默认 false，由代码评审显式开放）</summary>
    public bool CustomSchedulable { get; set; }

    /// <summary>执行参数说明（表单提示用；无参数契约的执行器留空）</summary>
    public string? ParamsHint { get; set; }

    /// <summary>执行参数是否必填（true 时表单强制填写；具体格式由执行器自行解析）</summary>
    public bool ParamsRequired { get; set; }

    /// <summary>
    /// 执行参数语义契约（JSON Schema 子集的 JSON 文本）：供表单提示、AI 提案预检与注册期自检共用同一判据。
    /// <see cref="CustomSchedulable"/> 的执行器必须声明；无参数的执行器声明 <c>{"type":"object","additionalProperties":false}</c>。
    /// </summary>
    public string? ParamsSchema { get; set; }
}