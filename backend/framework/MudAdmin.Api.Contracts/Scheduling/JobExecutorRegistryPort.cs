using MudAdmin.Api.Contracts.Scheduling;
namespace MudAdmin.Api.Contracts.Scheduling;

/// <summary>执行器注册表端口（只读视图：name → 执行器类型 + 元数据；实现由基础设施层扫描 [JobExecutor]）</summary>
public interface IJobExecutorRegistry
{
    /// <summary>注册表 snapshot：executorName → 元数据</summary>
    IReadOnlyDictionary<string, JobExecutorDescriptor> All { get; }

    /// <summary>按执行器名解析（找不到返回 null；比较忽略大小写）</summary>
    JobExecutorDescriptor? Resolve(string name);
}

/// <summary>单个执行器的元数据</summary>
public sealed record JobExecutorDescriptor(string Name, Type JobType, string Group, string? Description)
{
    /// <summary>最大重试次数（特性声明 → 否则默认 3；任务配置可再覆盖）</summary>
    public int MaxRetryTimes { get; init; } = JobRetryDefaults.MaxRetryTimes;

    /// <summary>重试间隔（秒，特性声明 → 否则默认 5；任务配置可再覆盖）</summary>
    public int RetryInterval { get; init; } = JobRetryDefaults.RetryInterval;

    /// <summary>是否允许在调度中心创建自定义定时任务（仅显式开放的执行器可被选用）</summary>
    public bool CustomSchedulable { get; init; }

    /// <summary>执行参数说明（表单提示用）</summary>
    public string? ParamsHint { get; init; }

    /// <summary>执行参数是否必填</summary>
    public bool ParamsRequired { get; init; }

    /// <summary>执行参数语义契约（JSON Schema 子集；CustomSchedulable 执行器必须声明）</summary>
    public string? ParamsSchema { get; init; }
}

/// <summary>重试策略缺省值唯一来源（特性未声明、配置未覆盖、JobDataMap 缺键时共用）</summary>
public static class JobRetryDefaults
{
    public const int MaxRetryTimes = 3;
    public const int RetryInterval = 5;
}