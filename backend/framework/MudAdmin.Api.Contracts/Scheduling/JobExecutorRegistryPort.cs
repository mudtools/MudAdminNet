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

/// <summary>单个执行器的元数据（对应源端 @JobExecutor 注解 + 服务端任务属性）</summary>
public sealed record JobExecutorDescriptor(string Name, Type JobType, string Group, string? Description)
{
    /// <summary>最大重试次数（默认 3；可被任务配置覆盖）</summary>
    public int MaxRetryTimes { get; init; } = 3;

    /// <summary>重试间隔（秒，默认 5）</summary>
    public int RetryInterval { get; init; } = 5;
}