using System.Collections.Concurrent;
using System.Reflection;

using MudAdmin.Api.Contracts.Scheduling;

using Quartz;

namespace MudAdmin.Platform.Scheduling.Execution;

/// <summary>
/// 执行器注册表：扫描程序集内所有带 <see cref="MudAdmin.SharedKernel.Attributes.JobExecutorAttribute"/> 的 IJob 类型。
/// 启动期构建，运行期只读（对应 docs/需求说明-01-系统基础设施.md FrozenDictionary 场景，此处以并发字典承载）。
/// 端口定义于 Api.Contracts（JobExecutorRegistryPort），本类为基础设施实现。
/// </summary>
public sealed class JobExecutorRegistry : IJobExecutorRegistry
{
    private readonly ConcurrentDictionary<string, JobExecutorDescriptor> _executors;

    public JobExecutorRegistry(IEnumerable<Assembly> assemblies)
    {
        var executors = new ConcurrentDictionary<string, JobExecutorDescriptor>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in EnumerateExecutorTypes(assemblies))
        {
            var attribute = type.GetCustomAttribute<JobExecutorAttribute>()!;
            var descriptor = CreateDescriptor(attribute, type);
            JobParameterSchemaValidator.EnsureDeclared(descriptor);
            if (!executors.TryAdd(attribute.Name, descriptor))
            {
                throw new InvalidOperationException(
                    $"执行器名冲突：{type.FullName} 与现有 {executors[attribute.Name].JobType.FullName} 均声明为 [{attribute.Name}]");
            }
        }

        _executors = executors;
    }

    /// <summary>
    /// 扫描一组程序集内的执行器名（[JobExecutor]），用于切片的拓扑归属范围。
    /// 与注册表构造共用同一套判定，避免两处反射口径漂移。
    /// </summary>
    internal static HashSet<string> ScanExecutorNames(IEnumerable<Assembly> assemblies)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in EnumerateExecutorTypes(assemblies))
        {
            names.Add(type.GetCustomAttribute<JobExecutorAttribute>()!.Name);
        }

        return names;
    }

    private static IEnumerable<Type> EnumerateExecutorTypes(IEnumerable<Assembly> assemblies)
    {
        foreach (var assembly in assemblies)
        {
            foreach (var type in assembly.GetTypes())
            {
                if (type.GetCustomAttribute<JobExecutorAttribute>() is not null
                    && typeof(IJob).IsAssignableFrom(type) && !type.IsAbstract)
                {
                    yield return type;
                }
            }
        }
    }

    /// <summary>特性元数据 → 注册表描述（-1 = 未声明，回退缺省值；0 是合法声明，不能被吞掉）</summary>
    internal static JobExecutorDescriptor CreateDescriptor(JobExecutorAttribute attribute, Type type)
        => new(attribute.Name, type, attribute.Group, attribute.Description)
        {
            MaxRetryTimes = attribute.MaxRetryTimes >= 0 ? attribute.MaxRetryTimes : JobRetryDefaults.MaxRetryTimes,
            RetryInterval = attribute.RetryInterval >= 0 ? attribute.RetryInterval : JobRetryDefaults.RetryInterval,
            CustomSchedulable = attribute.CustomSchedulable,
            ParamsHint = attribute.ParamsHint,
            ParamsRequired = attribute.ParamsRequired,
            ParamsSchema = attribute.ParamsSchema
        };

    public IReadOnlyDictionary<string, JobExecutorDescriptor> All => _executors;

    public JobExecutorDescriptor? Resolve(string name)
        => _executors.TryGetValue(name, out var descriptor) ? descriptor : null;
}