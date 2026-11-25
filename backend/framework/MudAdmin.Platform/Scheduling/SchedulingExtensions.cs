using System.Globalization;
using System.Reflection;

using Microsoft.Extensions.Options;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Platform.Health;
using MudAdmin.Platform.Scheduling.Semantics;

using SchedulingOptions = MudAdmin.SharedKernel.Options.SchedulingOptions;

namespace MudAdmin.Platform.Scheduling;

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
    public static IServiceCollection AddMudAdminScheduling(this IServiceCollection services,
        IConfiguration configuration,
        params Assembly[] executorAssemblies)
    {
        // 单次绑定：Broadcast 作为 SchedulingOptions 的嵌套属性，配置节与 Options 类完全同构
        services.Configure<SchedulingOptions>(configuration.GetSection("Scheduling"));
        var options = configuration.GetSection("Scheduling").Get<SchedulingOptions>() ?? new SchedulingOptions();
        // 连接串优先 Scheduling:ConnectionString；未配置时回落业务库（FreeSql:ConnectionString），provider 同步回落
        var (schedulerConnectionString, adoProvider) = SchedulingAdoStore.Resolve(options, configuration);
        // 未完成安装/未注入连接串时回退 RAMJobStore：保证安装向导可启动，安装完成后重启即自动切换 AdoJobStore
        var useAdoStore = options.UseAdoStore && !string.IsNullOrWhiteSpace(schedulerConnectionString);
        // SQLite 全局写锁不支持 Quartz clustered 模式（Initialize 直接抛 InvalidConfigurationException），强制单机
        var sqliteAdoStore = useAdoStore && string.Equals(adoProvider, "sqlite", StringComparison.OrdinalIgnoreCase);
        options.UseAdoStore = useAdoStore;
        services.PostConfigure<SchedulingOptions>(configured =>
        {
            configured.UseAdoStore = useAdoStore;
            configured.ConnectionString = schedulerConnectionString ?? string.Empty;
            // 回落业务库时必须同步 provider：否则后续解析会拿着 postgres 连接串按默认 mysql 建连
            configured.AdoProvider = adoProvider;
        });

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
        // 实例注册表：静态分片的实例全集来源。Redis = 多实例心跳（生产）；Single = 单机固定自身。
        // 两宿主都注册（含 ManageOnly 的管理端）：运维页需要看到 Api 与 Worker 两侧存活与角色，
        // 只让执行端注册会导致管理页永远看不到自己、也无法判断执行端是否失联（docs v2.0 §D3）。
        if (string.Equals(options.InstanceRegistry, "Redis", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<IInstanceRegistry, RedisInstanceRegistry>();
            services.AddHostedService<SchedulingInstanceHeartbeat>();
        }
        else
        {
            var role = options.ManageOnly ? "api" : "worker";
            services.AddSingleton<IInstanceRegistry>(_ => new SingleInstanceRegistry(options.InstanceId, role));
        }
        services.AddSingleton<IJobRetryPolicy, ExponentialBackoffJobRetryPolicy>();
        services.AddSingleton<IMapReduceExecutor, InProcessMapReduceExecutor>();

        // 3.1) 广播路由：开发默认 InProcess（单机直发）；生产配置 Scheduling:Broadcast:Transport=RabbitMQ 启用
        //       fanout exchange + 每实例独占队列。RabbitMqBroadcastRouter 以单例承载三个身份
        //       （IBroadcastRouter / RabbitMqBroadcastRouter / IHostedService），保证订阅端与宿主管
        //       理的是同一个实例；IHostedService 注册必须先于 BroadcastSubscriptionService（见 5.2），
        //       确保先建立连接与队列再开始消费。
        if (options.Broadcast.UseRabbitMq)
        {
            services.AddSingleton<RabbitMqBroadcastRouter>();
            services.AddSingleton<IBroadcastRouter>(sp => sp.GetRequiredService<RabbitMqBroadcastRouter>());
            services.AddHostedService(sp => sp.GetRequiredService<RabbitMqBroadcastRouter>());
            // 就绪检查与 Router 注册同处（M4）：复用既有连接，不另建探测连接
            services.AddHealthChecks().AddCheck<RabbitMqHealthCheck>("rabbitmq", tags: ["ready"]);
        }
        else
        {
            services.AddSingleton<IBroadcastRouter, InProcessBroadcastRouter>();
        }

        // 4) Quartz 调度器（4.x builder API）
        services.AddQuartz(q =>
        {
            if (useAdoStore)
            {
                // AdoJobStore 五方言（QRTZ_* 表脚本见 db/quartz/，docs §5.7）：
                //   mysql（默认，MySqlConnector）/ sqlserver（Microsoft.Data.SqlClient）/ postgres（Npgsql）/ oracle
                //   sqlite（Microsoft.Data.Sqlite，FreeSql.Provider.SqliteCore 与 Quartz UseSqlite 共用；本地开发/测试免装数据库；生产集群不推荐——SQLite 全局写锁 + 强制 serializable）
                // 注：sqlserver/postgres/oracle 驱动由 FreeSql.Provider.* 传递引入；
                //     mysql 由 FreeSql.Provider.MySqlConnector 与 Quartz 共用同一 MySqlConnector 驱动
                //     （不要再引入 FreeSql.Provider.MySql：它携带 MySql.Data，会与 Quartz 形成两套驱动）；
                //     sqlite 驱动为显式包引用。
                q.UsePersistentStore(store =>
                {
                    switch (adoProvider.ToLowerInvariant())
                    {
                        case "sqlserver":
                            store.UseSqlServer(schedulerConnectionString ?? string.Empty);
                            break;
                        case "postgres":
                        case "postgresql":
                            store.UsePostgres(schedulerConnectionString ?? string.Empty);
                            break;
                        case "oracle":
                            store.UseOracle(schedulerConnectionString ?? string.Empty);
                            break;
                        case "sqlite":
                            store.UseSqlite(schedulerConnectionString ?? string.Empty);
                            break;
                        default:
                            store.UseMySqlConnector(schedulerConnectionString ?? string.Empty);
                            break;
                    }

                    store.ConfigureStore(storeOptions =>
                    {
                        storeOptions.TablePrefix = options.TablePrefix;
                        storeOptions.StoreJobDataAsStrings = true;
                    });
                    if (options.EnableClustering && !sqliteAdoStore)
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
        //    表结构自愈必须注册在调度器之前：IHostedService 按注册顺序启动，缺表时先补建再初始化 Quartz
        if (useAdoStore)
        {
            services.AddHostedService<QuartzSchemaInitializer>();
        }

        services.AddQuartzHostedService(o => o.WaitForJobsToComplete = true);

        // 5.1) 启动引导：把 Scheduling:Jobs 与未配置的执行器注册进调度器
        services.AddHostedService<JobSchedulerBootstrap>();

        // 5.2) 广播投递端：仅执行宿主（非 ManageOnly）订阅 fanout 消息，实例收到后触发本地执行
        if (!options.ManageOnly)
        {
            services.AddHostedService<BroadcastSubscriptionService>();
        }

        // 6) 调度管理端口（契约层 MudAdmin.Api.Contracts.Scheduling.IJobScheduler；供管理 API 与测试使用）
        services.AddSingleton<IJobScheduler, QuartzJobScheduler>();

        return services;
    }
}

/// <summary>
/// 基于 Quartz IScheduler 的调度管理实现（触发器/暂停/恢复/枚举）。
/// 身份约定（docs v2.0 §D1）：JobKey.Name = 执行器名，Group = 配置分组；
/// 手动触发与列表按执行器名寻址，另对旧注册语义（JobKey.Name=配置名）做 JobDataMap 兜底扫描。
/// </summary>
public sealed class QuartzJobScheduler(
    ISchedulerFactory schedulerFactory,
    IJobExecutorRegistry registry,
    IOptions<SchedulingOptions> options) : IJobScheduler
{
    /// <summary>管理面可写：共享 AdoJobStore，或本宿主就是执行端（RAM 模式下单机自洽）</summary>
    public bool Manageable => options.Value.UseAdoStore || !options.Value.ManageOnly;

    public async Task TriggerAsync(string executorName, string? jobParams = null, string? wfContext = null,
        CancellationToken ct = default)
    {
        var descriptor = registry.Resolve(executorName)
                          ?? throw new KeyNotFoundException($"执行器不存在：{executorName}");
        var scheduler = await schedulerFactory.GetScheduler(ct);
        var jobKey = await ResolveJobKeyAsync(scheduler, descriptor, ct);
        var data = new JobDataMap
        {
            [MudAdminJob.ExecutorNameKey] = descriptor.Name,
            [MudAdminJob.JobParamsKey] = jobParams ?? string.Empty,
            [MudAdminJob.WfContextKey] = wfContext ?? string.Empty,
            [MudAdminJob.MaxRetryTimesKey] = descriptor.MaxRetryTimes.ToString(CultureInfo.InvariantCulture),
            [MudAdminJob.RetryIntervalKey] = descriptor.RetryInterval.ToString(CultureInfo.InvariantCulture)
        };
        await scheduler.TriggerJob(jobKey, data, ct);
    }

    public async Task PauseAsync(string group = "mudadmin", CancellationToken ct = default)
    {
        var scheduler = await schedulerFactory.GetScheduler(ct);
        await scheduler.PauseJobGroups(GroupMatcher<JobKey>.GroupEquals(group), ct);
    }

    public async Task ResumeAsync(string group = "mudadmin", CancellationToken ct = default)
    {
        var scheduler = await schedulerFactory.GetScheduler(ct);
        await scheduler.ResumeJobGroups(GroupMatcher<JobKey>.GroupEquals(group), ct);
    }

    public async Task PauseJobAsync(string name, string group, CancellationToken ct = default)
    {
        var scheduler = await schedulerFactory.GetScheduler(ct);
        await scheduler.PauseJob(new JobKey(name, group), ct);
    }

    public async Task ResumeJobAsync(string name, string group, CancellationToken ct = default)
    {
        var scheduler = await schedulerFactory.GetScheduler(ct);
        await scheduler.ResumeJob(new JobKey(name, group), ct);
    }

    public async Task<IReadOnlyList<JobScheduleItem>> GetJobsAsync(CancellationToken ct = default)
    {
        var scheduler = await schedulerFactory.GetScheduler(ct);
        var keys = await scheduler.GetJobKeys(GroupMatcher<JobKey>.AnyGroup(), ct);
        var items = new List<JobScheduleItem>(keys.Count);

        foreach (var key in keys)
        {
            var detail = await scheduler.GetJobDetail(key, ct);
            if (detail is null)
            {
                continue;
            }

            var executorName = detail.JobDataMap.GetString(MudAdminJob.ExecutorNameKey) ?? key.Name;
            var triggers = await scheduler.GetTriggersOfJob(key, ct);

            string triggerType = "manual";
            string? cron = null;
            int? intervalSeconds = null;
            DateTimeOffset? nextFireTime = null;
            var paused = triggers.Count > 0;

            foreach (var trigger in triggers)
            {
                if (trigger is ICronTrigger { CronExpressionString: { } expression })
                {
                    triggerType = "cron";
                    cron = expression;
                }
                else if (trigger is ISimpleTrigger simple && !string.Equals(triggerType, "cron", StringComparison.Ordinal))
                {
                    triggerType = "interval";
                    intervalSeconds = (int)Math.Round(simple.RepeatInterval.TotalSeconds);
                }
                else
                {
                    // 其它触发器（日历/日间）按固定间隔口径展示
                    triggerType = string.Equals(triggerType, "manual", StringComparison.Ordinal) ? "interval" : triggerType;
                }

                if (trigger.NextFireTimeUtc is { } fireTime && (nextFireTime is null || fireTime < nextFireTime))
                {
                    nextFireTime = fireTime;
                }

                if (await scheduler.GetTriggerState(trigger.Key, ct) != TriggerState.Paused)
                {
                    paused = false;
                }
            }

            items.Add(new JobScheduleItem(key.Name, key.Group, executorName, detail.Description,
                triggerType, cron, intervalSeconds, nextFireTime, paused));
        }

        return items;
    }

    /// <summary>按执行器名解析 JobKey：优先同名，其次扫描 JobDataMap.executorName（兼容配置名≠执行器名的旧注册）</summary>
    private static async Task<JobKey> ResolveJobKeyAsync(IScheduler scheduler, JobExecutorDescriptor descriptor, CancellationToken ct)
    {
        var keys = await scheduler.GetJobKeys(GroupMatcher<JobKey>.AnyGroup(), ct);
        var byName = keys.FirstOrDefault(k => string.Equals(k.Name, descriptor.Name, StringComparison.OrdinalIgnoreCase));
        if (byName is not null)
        {
            return byName;
        }

        foreach (var key in keys)
        {
            var detail = await scheduler.GetJobDetail(key, ct);
            if (detail is not null
                && string.Equals(detail.JobDataMap.GetString(MudAdminJob.ExecutorNameKey), descriptor.Name,
                    StringComparison.OrdinalIgnoreCase))
            {
                return key;
            }
        }

        throw new KeyNotFoundException($"执行器 {descriptor.Name} 尚未注册到调度器");
    }
}