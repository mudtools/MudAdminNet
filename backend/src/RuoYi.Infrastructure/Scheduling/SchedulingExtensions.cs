using System.Reflection;
using Microsoft.Extensions.Options;
using Quartz;
using RuoYi.Api.Contracts.Scheduling;
using RuoYi.Infrastructure.Scheduling.Semantics;

namespace RuoYi.Infrastructure.Scheduling;

/// <summary>
/// 调度装配入口（宿主 Program.cs 调用；docs §5.7）：
/// - 注册 Quartz 调度器（RAMJobStore 默认 / AdoJobStore 按配置切换）+ HostedService
/// - 注册执行器注册表（扫描 [JobExecutor] 标注的 IJob 类型）+ Job 类型 DI 注册（供 Quartz JobFactory 解析）
/// - 注册自研语义组件：重试（IJobRetryPolicy）、广播（IBroadcastRouter）、实例注册表（静态分片）、MapReduce
/// 说明：本文位于 Infrastructure 层，只依赖 DI/Quartz，不依赖 ASP.NET Core MVC。
/// </summary>
public static class SchedulingExtensions
{
    /// <summary>
    /// 装配调度能力。执行器程序集需显式传入（宿主侧执行器所在程序集，例如 typeof(Program).Assembly）。
    /// </summary>
    public static IServiceCollection AddRuoYiScheduling(this IServiceCollection services,
        IConfiguration configuration,
        params Assembly[] executorAssemblies)
    {
        services.Configure<SchedulingOptions>(configuration.GetSection("Scheduling"));
        var options = configuration.GetSection("Scheduling").Get<SchedulingOptions>() ?? new SchedulingOptions();

        // 1) 执行器注册表（构造函数即扫描 + 校验名称冲突）
        var registry = new JobExecutorRegistry(
            executorAssemblies.Append(typeof(SchedulingExtensions).Assembly).Distinct());
        services.AddSingleton<IJobExecutorRegistry>(registry);

        // 2) Job 类型注册到 DI（Quartz MicrosoftDependencyInjectionJobFactory 从容器解析 IJob）
        foreach (var descriptor in registry.All.Values)
        {
            services.AddTransient(descriptor.JobType);
        }

        // 3) 自研语义组件
        services.AddSingleton<IJobRetryPolicy, ExponentialBackoffJobRetryPolicy>();
        services.AddSingleton<IBroadcastRouter, InProcessBroadcastRouter>();
        services.AddSingleton<IInstanceRegistry>(
            _ => new SingleInstanceRegistry(options.InstanceId));
        services.AddSingleton<IMapReduceExecutor, InProcessMapReduceExecutor>();

        // 4) Quartz 调度器（4.x builder API）
        services.AddQuartz(q =>
        {
            if (options.UseAdoStore)
            {
                // MySQL（MySqlConnector 驱动，QRTZ_* 表脚本见 docs）；其他方言按需扩展
                q.UsePersistentStore(store =>
                {
                    store.UseMySqlConnector(options.ConnectionString);
                    store.ConfigureStore(storeOptions =>
                    {
                        storeOptions.TablePrefix = options.TablePrefix;
                        storeOptions.StoreJobDataAsStrings = true;
                    });
                    if (options.EnableClustering)
                    {
                        store.UseClustering(_ =>
                        {
                            // 集群 check-in 间隔保留默认；多实例需各自 scheduler.instanceId
                        });
                    }
                });
            }
            else
            {
                q.UseInMemoryStore();
            }

            q.UseDefaultThreadPool(options.ThreadCount);
        });

        // 5) HostedService：随宿主启动/停止调度器（WaitForJobsToComplete 避免停服打断任务）
        services.AddQuartzHostedService(o => o.WaitForJobsToComplete = true);

        // 5.1) 启动引导：把 Scheduling:Jobs 与未配置的执行器注册进调度器
        services.AddHostedService<JobSchedulerBootstrap>();

        // 5.2) 广播投递端：仅执行宿主（非 ManageOnly）订阅 fanout 消息，实例收到后触发本地执行
        if (!options.ManageOnly)
        {
            services.AddHostedService<BroadcastSubscriptionService>();
        }

        // 6) 调度管理端口（契约层 RuoYi.Api.Contracts.Scheduling.IJobScheduler；供管理 API 与测试使用）
        services.AddSingleton<IJobScheduler, QuartzJobScheduler>();

        return services;
    }
}

/// <summary>基于 Quartz IScheduler 的调度管理实现（触发器/暂停/恢复/枚举）</summary>
public sealed class QuartzJobScheduler(ISchedulerFactory schedulerFactory, IJobExecutorRegistry registry)
    : IJobScheduler
{
    public async Task TriggerAsync(string executorName, string? jobParams = null, string? wfContext = null,
        CancellationToken ct = default)
    {
        var descriptor = registry.Resolve(executorName)
                          ?? throw new KeyNotFoundException($"执行器不存在：{executorName}");
        var scheduler = await schedulerFactory.GetScheduler(ct);
        var data = new JobDataMap
        {
            [RuoYiJob.ExecutorNameKey] = descriptor.Name,
            [RuoYiJob.JobParamsKey] = jobParams ?? string.Empty,
            [RuoYiJob.WfContextKey] = wfContext ?? string.Empty,
            [RuoYiJob.MaxRetryTimesKey] = descriptor.MaxRetryTimes,
            [RuoYiJob.RetryIntervalKey] = descriptor.RetryInterval
        };
        await scheduler.TriggerJob(new JobKey(descriptor.Name, descriptor.Group), data, ct);
    }

    public async Task PauseAsync(string group = "ruoyi", CancellationToken ct = default)
    {
        var scheduler = await schedulerFactory.GetScheduler(ct);
        await scheduler.PauseJobGroups(GroupMatcher<JobKey>.GroupEquals(group), ct);
    }

    public async Task ResumeAsync(string group = "ruoyi", CancellationToken ct = default)
    {
        var scheduler = await schedulerFactory.GetScheduler(ct);
        await scheduler.ResumeJobGroups(GroupMatcher<JobKey>.GroupEquals(group), ct);
    }

    public async Task<IReadOnlyList<(string Name, string Group)>> GetRegisteredJobsAsync(CancellationToken ct = default)
    {
        var scheduler = await schedulerFactory.GetScheduler(ct);
        var keys = await scheduler.GetJobKeys(GroupMatcher<JobKey>.AnyGroup(), ct);
        return keys.Select(k => (k.Name, k.Group)).ToList();
    }
}