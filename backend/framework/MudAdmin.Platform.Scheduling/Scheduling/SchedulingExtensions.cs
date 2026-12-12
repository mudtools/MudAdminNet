using System.Globalization;
using System.Reflection;

using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Platform.Health;
using MudAdmin.Platform.Scheduling.Semantics;

using SchedulingOptions = MudAdmin.SharedKernel.Options.SchedulingOptions;

namespace MudAdmin.Platform.Scheduling;

/// <summary>
/// 调度装配入口（宿主 Program.cs 调用；docs/需求说明-01-系统基础设施.md）：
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
        // 启动即校验 Jobs 的 Cron/间隔/键唯一性：错误配置在启动期拒绝，不等 Quartz 初始化或首次触发才暴露
        services.AddSingleton<IValidateOptions<SchedulingOptions>, SchedulingOptionsValidator>();
        services.AddOptions<SchedulingOptions>().ValidateOnStart();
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

        // 1) 执行器注册表（构造函数即扫描 + 校验名称冲突）。
        //    执行器程序集全部由宿主显式传入：平台自带清理任务只归属 JobWorker，不能无条件追加本程序集，
        //    否则 AiWorker 也会注册并重复执行（评审 F3/A4）。
        var registry = new JobExecutorRegistry(executorAssemblies.Distinct());
        services.AddSingleton<IJobExecutorRegistry>(registry);

        // 2) Job 类型注册到 DI（Quartz MicrosoftDependencyInjectionJobFactory 从容器解析 IJob）
        foreach (var descriptor in registry.All.Values)
        {
            services.AddTransient(descriptor.JobType);
        }

        // 3) 自研语义组件
        // 实例注册表：静态分片的实例全集来源。Redis = 多实例心跳（生产）；Single = 单机固定自身。
        // 两宿主都注册（含 ManageOnly 的管理端）：运维页需要看到 Api 与 Worker 两侧存活与角色，
        // 只让执行端注册会导致管理页永远看不到自己、也无法判断执行端是否失联（docs/需求说明-01-系统基础设施.md）。
        if (string.Equals(options.InstanceRegistry, "Redis", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<IInstanceRegistry, RedisInstanceRegistry>();
            services.AddHostedService<SchedulingInstanceHeartbeat>();
        }
        else
        {
            var role = options.ManageOnly ? "api" : "worker";
            // 管理端角色固定 api：InstanceRole 是执行端用来区分同类执行端的键（默认 worker），
            // 若也传给管理端会把 api 覆盖成 worker（运维页据此判断执行端存活，必须准确）
            services.AddSingleton<IInstanceRegistry>(
                _ => new SingleInstanceRegistry(options.InstanceId, role,
                    options.ManageOnly ? null : options.InstanceRole));
        }
        services.AddSingleton<IJobRetryPolicy, ExponentialBackoffJobRetryPolicy>();
        services.AddSingleton<IMapReduceExecutor, InProcessMapReduceExecutor>();

        // 调度日志落库（执行器基类只依赖 IJobLogWriter 端口；原在 Platform，随调度能力下沉）
        services.AddScoped<IJobLogWriter, SysJobLogWriter>();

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
            // 就绪检查与 Router 注册同处：复用既有连接，不另建探测连接
            services.AddHealthChecks().AddCheck<RabbitMqHealthCheck>("rabbitmq", tags: ["ready"]);
        }
        else
        {
            services.AddSingleton<IBroadcastRouter, InProcessBroadcastRouter>();
        }

        // 4) Quartz 调度器（4.x builder API）：具名调度器，多执行端各自隔离触发器与 JobStore
        services.AddQuartz(options.SchedulerName, q =>
        {
            if (useAdoStore)
            {
                // AdoJobStore 五方言（QRTZ_* 表脚本见 db/quartz/，docs/需求说明-01-系统基础设施.md）：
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

        // Quartz 4.x 的具名注册把 ISchedulerFactory / IScheduler 注册为「按 SchedulerName 键控」服务：
        // 非键控解析（ValidateOnBuild、未标注 [FromKeyedServices] 的构造函数）会报
        // "Unable to resolve service for type 'Quartz.ISchedulerFactory'"。
        // 这里补一个非键控转发到本端调度器名，保证平台组件与容器校验都能解析。
        if (!services.Any(static d => d.ServiceType == typeof(ISchedulerFactory) && d.ServiceKey is null))
        {
            services.AddSingleton(sp => sp.GetRequiredKeyedService<ISchedulerFactory>(options.SchedulerName));
        }

        // 5) HostedService：随宿主启动/停止调度器（WaitForJobsToComplete 避免停服打断任务）
        //    表结构自愈必须注册在调度器之前：IHostedService 按注册顺序启动，缺表时先补建再初始化 Quartz。
        //    以工厂注册：允许镜像调度器（AddMudAdminSchedulingMirror）指定自己的表前缀，而不影响本端前缀。
        if (useAdoStore)
        {
            services.AddSingleton<IHostedService>(sp => new QuartzSchemaInitializer(
                sp.GetRequiredService<IOptions<SchedulingOptions>>(),
                sp.GetRequiredService<IConfiguration>(),
                sp.GetRequiredService<ILogger<QuartzSchemaInitializer>>(),
                sp.GetServices<SchedulerMirror>()));
        }

        // 管理端只读写共享 JobStore，不启动调度器（Created 态）：否则 Api 进程会一并消费到期触发器，
        // 与 JobWorker 形成双宿主重复执行。Quartz 除 Shutdown 外的管理操作在未启动状态下均可用，
        // 手动触发写入的 MT_ 触发器由执行端启动后按 misfire 策略补跑。
        // 注意：不能只依赖 AddQuartzHostedService 的 AutoStart=false —— 具名注册在 Quartz 4.7.3 中
        // 仍会启动调度器（实测 Api 与 JobWorker 重复执行 workflowTrigger），管理端改走显式生命周期。
        if (options.ManageOnly)
        {
            services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ManageOnlySchedulerLifecycle>());
        }
        else
        {
            services.AddQuartzHostedService(options.SchedulerName, o =>
            {
                o.AutoStart = true;
                o.WaitForJobsToComplete = true;
            });
        }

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
/// 身份约定（docs/需求说明-01-系统基础设施.md）：JobKey.Name = 执行器名，Group = 配置分组；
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
        var scheduler = await schedulerFactory.LookupScheduler(options.Value.SchedulerName, ct)
            ?? throw new InvalidOperationException($"未找到调度器 {options.Value.SchedulerName}：本端 Quartz 未注册或名称不匹配");
        var jobKey = await ResolveJobKeyAsync(scheduler, descriptor, ct);

        // 只覆盖本次显式提供的键：未传的参数沿用 JobDetail 的持久默认值（MergedJobDataMap 语义）；
        // 重试参数由 JobDetail 承载，手动触发不再写死覆盖，避免绕过配置/特性声明的重试策略。
        var data = new JobDataMap { [MudAdminJob.ExecutorNameKey] = descriptor.Name };
        if (jobParams is not null)
        {
            data[MudAdminJob.JobParamsKey] = jobParams;
        }

        if (wfContext is not null)
        {
            data[MudAdminJob.WfContextKey] = wfContext;
        }

        await scheduler.TriggerJob(jobKey, data, ct);
    }

    public async Task PauseAsync(string group = "mudadmin", CancellationToken ct = default)
    {
        var scheduler = await schedulerFactory.LookupScheduler(options.Value.SchedulerName, ct)
            ?? throw new InvalidOperationException($"未找到调度器 {options.Value.SchedulerName}：本端 Quartz 未注册或名称不匹配");
        await scheduler.PauseJobGroups(GroupMatcher<JobKey>.GroupEquals(group), ct);
    }

    public async Task ResumeAsync(string group = "mudadmin", CancellationToken ct = default)
    {
        var scheduler = await schedulerFactory.LookupScheduler(options.Value.SchedulerName, ct)
            ?? throw new InvalidOperationException($"未找到调度器 {options.Value.SchedulerName}：本端 Quartz 未注册或名称不匹配");
        await scheduler.ResumeJobGroups(GroupMatcher<JobKey>.GroupEquals(group), ct);
    }

    public async Task PauseJobAsync(string name, string group, CancellationToken ct = default)
    {
        var scheduler = await schedulerFactory.LookupScheduler(options.Value.SchedulerName, ct)
            ?? throw new InvalidOperationException($"未找到调度器 {options.Value.SchedulerName}：本端 Quartz 未注册或名称不匹配");
        var key = new JobKey(name, group);
        await EnsureJobExistsAsync(scheduler, key, ct);
        await scheduler.PauseJob(key, ct);
    }

    public async Task ResumeJobAsync(string name, string group, CancellationToken ct = default)
    {
        var scheduler = await schedulerFactory.LookupScheduler(options.Value.SchedulerName, ct)
            ?? throw new InvalidOperationException($"未找到调度器 {options.Value.SchedulerName}：本端 Quartz 未注册或名称不匹配");
        var key = new JobKey(name, group);
        await EnsureJobExistsAsync(scheduler, key, ct);
        await scheduler.ResumeJob(key, ct);
    }

    private static async Task EnsureJobExistsAsync(IScheduler scheduler, JobKey key, CancellationToken ct)
    {
        if (!await scheduler.Exists(key, ct))
        {
            throw new KeyNotFoundException(
                $"调度器中没有任务 {key.Name}（分组 {key.Group}），请确认执行端（JobWorker）已启动并完成注册");
        }
    }

    public async Task<IReadOnlyList<JobScheduleItem>> GetJobsAsync(CancellationToken ct = default)
    {
        var scheduler = await schedulerFactory.LookupScheduler(options.Value.SchedulerName, ct)
            ?? throw new InvalidOperationException($"未找到调度器 {options.Value.SchedulerName}：本端 Quartz 未注册或名称不匹配");
        return await ReadSchedulerAsync(scheduler, ct);
    }

    /// <summary>
    /// 把单个调度器的 JobDetail + Trigger 投影为统一任务视图。
    /// 本端单调度器与管理端聚合调度器（跨两套 SchedulerName/表前缀）共用同一套投影口径。
    /// </summary>
    internal static async Task<List<JobScheduleItem>> ReadSchedulerAsync(IScheduler scheduler, CancellationToken ct = default)
    {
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
            var scheduledCount = 0;
            var pausedCount = 0;

            foreach (var trigger in triggers)
            {
                // 手动触发（MT_*，默认组）只代表一次执行，不属于调度计划：
                // 否则会被投影成"固定间隔 0s"，且让任务永远显示为"有触发器"
                if (IsManualTrigger(trigger))
                {
                    continue;
                }

                scheduledCount++;
                if (trigger is ICronTrigger { CronExpressionString: { } expression })
                {
                    triggerType = "cron";
                    cron = expression;
                    intervalSeconds = null;
                }
                else if (trigger is ISimpleTrigger simple && !string.Equals(triggerType, "cron", StringComparison.Ordinal))
                {
                    triggerType = "interval";
                    intervalSeconds = (int)Math.Round(simple.RepeatInterval.TotalSeconds);
                }
                else if (string.Equals(triggerType, "manual", StringComparison.Ordinal))
                {
                    // 其它触发器（日历/日间）按固定间隔口径展示
                    triggerType = "interval";
                }

                if (trigger.NextFireTimeUtc is { } fireTime && (nextFireTime is null || fireTime < nextFireTime))
                {
                    nextFireTime = fireTime;
                }

                if (await scheduler.GetTriggerState(trigger.Key, ct) == TriggerState.Paused)
                {
                    pausedCount++;
                }
            }

            // 分组暂停与逐触发器暂停都算"已暂停"；无触发器任务只可能被分组整体暂停
            var paused = await scheduler.IsJobGroupPaused(key.Group, ct)
                         || (scheduledCount > 0 && pausedCount == scheduledCount);

            items.Add(new JobScheduleItem(key.Name, key.Group, executorName, detail.Description,
                triggerType, cron, intervalSeconds, nextFireTime, paused,
                detail.JobDataMap.GetString(MudAdminJob.JobParamsKey),
                GetInt(detail.JobDataMap, MudAdminJob.MaxRetryTimesKey, JobRetryDefaults.MaxRetryTimes),
                GetInt(detail.JobDataMap, MudAdminJob.RetryIntervalKey, JobRetryDefaults.RetryInterval)));
        }

        return items;
    }

    /// <summary>读取 JobDataMap 中的非负整数（AdoJobStore 以字符串存储；脏值回退缺省值）</summary>
    internal static int GetInt(JobDataMap map, string key, int fallback)
        => int.TryParse(map.GetString(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
           && parsed >= 0
            ? parsed
            : fallback;

    /// <summary>Quartz 手动触发：键名 MT_* 且位于默认组，并带 SchedulerConstants.ManualTrigger 标记</summary>
    internal static bool IsManualTrigger(ITrigger trigger)
        => string.Equals(trigger.JobDataMap.GetString(SchedulerConstants.ManualTrigger), "true",
               StringComparison.OrdinalIgnoreCase)
           || (trigger.Key.Group == TriggerKey.DefaultGroup
               && trigger.Key.Name.StartsWith("MT_", StringComparison.Ordinal));

    /// <summary>按执行器名解析 JobKey（JobKey.Name 即执行器名；跨分组取唯一同名任务）</summary>
    private static async Task<JobKey> ResolveJobKeyAsync(IScheduler scheduler, JobExecutorDescriptor descriptor,
        CancellationToken ct)
    {
        var keys = await scheduler.GetJobKeys(GroupMatcher<JobKey>.AnyGroup(), ct);
        var byName = keys.FirstOrDefault(k => string.Equals(k.Name, descriptor.Name, StringComparison.OrdinalIgnoreCase));
        if (byName is not null)
        {
            return byName;
        }

        throw new KeyNotFoundException(
            $"执行器 {descriptor.Name} 尚未注册到调度器，请确认执行端（JobWorker）已启动并完成注册");
    }
}

/// <summary>
/// 管理端只读镜像的另一套执行端调度器（独立 SchedulerName + QRTZ_* 表前缀）。
/// 用于「一个 Api 管理多个执行端」：Api 主调度器对应 JobWorker（mudadmin / QRTZ_），
/// 镜像对应 AiWorker（mudadmin-ai / QRTZ_AI_）。两套物理表集互不干扰，列表/触发/暂停经聚合器跨库聚合。
/// </summary>
public sealed record SchedulerMirror(string Name, string TablePrefix);

/// <summary>
/// 为管理端追加一个只读镜像调度器，并把 <see cref="IJobScheduler"/> 升级为跨调度器聚合实现。
/// 不注册执行器注册表/启动引导/心跳——任务拓扑由对应执行端注册，本端只做读写与表自愈。
/// </summary>
public static class SchedulingMirrorExtensions
{
    public static IServiceCollection AddMudAdminSchedulingMirror(this IServiceCollection services,
        IConfiguration configuration, string schedulerName, string tablePrefix)
    {
        if (string.IsNullOrWhiteSpace(schedulerName) || string.IsNullOrWhiteSpace(tablePrefix))
        {
            throw new ArgumentException("镜像调度器必须同时指定 SchedulerName 与 TablePrefix");
        }

        var options = configuration.GetSection("Scheduling").Get<SchedulingOptions>() ?? new SchedulingOptions();
        if (string.Equals(schedulerName, options.SchedulerName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"镜像调度器名 {schedulerName} 与主调度器相同：会共用同一套触发器并互相抢任务");
        }

        var (schedulerConnectionString, adoProvider) = SchedulingAdoStore.Resolve(options, configuration);
        var useAdoStore = options.UseAdoStore && !string.IsNullOrWhiteSpace(schedulerConnectionString);
        var sqliteAdoStore = useAdoStore && string.Equals(adoProvider, "sqlite", StringComparison.OrdinalIgnoreCase);

        services.AddQuartz(schedulerName, q =>
        {
            if (useAdoStore)
            {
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
                        storeOptions.TablePrefix = tablePrefix;
                        storeOptions.StoreJobDataAsStrings = true;
                    });
                    if (options.EnableClustering && !sqliteAdoStore)
                    {
                        store.UseClustering();
                    }
                });
            }
            else
            {
                q.UseInMemoryStore();
            }

            q.UseDefaultThreadPool(options.ThreadCount);
        });

        // 表结构自愈不在此单独注册：QuartzHostedService 启动时一次性创建全部调度器，
        // 镜像若另注册 IHostedService 会晚于它执行（拆分后 QRTZ_AI_* 缺表即启动失败）。
        // 主调度器的 QuartzSchemaInitializer 会在启动时枚举 SchedulerMirror 并一并补齐各前缀。

        // 管理端不启动该调度器：由 ManageOnlySchedulerLifecycle 创建（Created 态）供管理/RPC 使用，
        // 任务由执行端消费；这里不再注册 AddQuartzHostedService（见 AddMudAdminScheduling 的注释）。
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ManageOnlySchedulerLifecycle>());

        services.AddSingleton(new SchedulerMirror(schedulerName, tablePrefix));
        // 聚合器依赖全部镜像描述；后注册覆盖先注册的单调度器实现
        services.Replace(ServiceDescriptor.Singleton<IJobScheduler, AggregatingJobScheduler>());
        return services;
    }
}

/// <summary>
/// 跨多个具名调度器的聚合管理端口：列表/概览跨调度器合并，触发/暂停/恢复按执行器名路由到持有该任务的调度器。
/// 用于 Api 管理 JobWorker 与 AiWorker 两套物理隔离的调度器（docs/design/JobWorker执行端拆分方案 §9.5.3）。
/// </summary>
public sealed class AggregatingJobScheduler(
    IServiceProvider services,
    IJobExecutorRegistry registry,
    IOptions<SchedulingOptions> options,
    IEnumerable<SchedulerMirror> mirrors) : IJobScheduler
{
    private readonly IReadOnlyList<string> _schedulerNames =
    [
        options.Value.SchedulerName,
        .. mirrors.Select(mirror => mirror.Name).Distinct(StringComparer.Ordinal)
    ];

    /// <summary>管理面可写：共享 AdoJobStore，或本宿主就是执行端（RAM 模式下单机自洽）</summary>
    public bool Manageable => options.Value.UseAdoStore || !options.Value.ManageOnly;

    public async Task TriggerAsync(string executorName, string? jobParams = null, string? wfContext = null,
        CancellationToken ct = default)
    {
        var descriptor = registry.Resolve(executorName)
                          ?? throw new KeyNotFoundException($"执行器不存在：{executorName}");
        var (scheduler, _) = await ResolveForExecutorAsync(descriptor.Name, ct);
        var jobKey = await ResolveJobKeyAsync(scheduler, descriptor, ct);

        var data = new JobDataMap { [MudAdminJob.ExecutorNameKey] = descriptor.Name };
        if (jobParams is not null)
        {
            data[MudAdminJob.JobParamsKey] = jobParams;
        }

        if (wfContext is not null)
        {
            data[MudAdminJob.WfContextKey] = wfContext;
        }

        await scheduler.TriggerJob(jobKey, data, ct);
    }

    public async Task PauseAsync(string group = "mudadmin", CancellationToken ct = default)
    {
        foreach (var (scheduler, _) in await ResolveAllAsync(ct))
        {
            await scheduler.PauseJobGroups(GroupMatcher<JobKey>.GroupEquals(group), ct);
        }
    }

    public async Task ResumeAsync(string group = "mudadmin", CancellationToken ct = default)
    {
        foreach (var (scheduler, _) in await ResolveAllAsync(ct))
        {
            await scheduler.ResumeJobGroups(GroupMatcher<JobKey>.GroupEquals(group), ct);
        }
    }

    public async Task PauseJobAsync(string name, string group, CancellationToken ct = default)
    {
        var (scheduler, _) = await ResolveForJobAsync(name, group, ct);
        await scheduler.PauseJob(new JobKey(name, group), ct);
    }

    public async Task ResumeJobAsync(string name, string group, CancellationToken ct = default)
    {
        var (scheduler, _) = await ResolveForJobAsync(name, group, ct);
        await scheduler.ResumeJob(new JobKey(name, group), ct);
    }

    public async Task<IReadOnlyList<JobScheduleItem>> GetJobsAsync(CancellationToken ct = default)
    {
        var items = new List<JobScheduleItem>();
        foreach (var (scheduler, _) in await ResolveAllAsync(ct))
        {
            items.AddRange(await QuartzJobScheduler.ReadSchedulerAsync(scheduler, ct));
        }

        // 同一执行器名理论上只属于一个执行端；防御式去重避免两个调度器出现同名任务时列表重复
        return items
            .GroupBy(item => $"{item.Name}\u001f{item.Group}", StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();
    }

    private async Task<IReadOnlyList<(IScheduler Scheduler, string Name)>> ResolveAllAsync(CancellationToken ct)
    {
        var result = new List<(IScheduler, string)>(_schedulerNames.Count);
        foreach (var name in _schedulerNames)
        {
            var factory = services.GetRequiredKeyedService<ISchedulerFactory>(name);
            var scheduler = await factory.LookupScheduler(name, ct)
                           ?? throw new InvalidOperationException($"未找到调度器 {name}：本端 Quartz 未注册或名称不匹配");
            result.Add((scheduler, name));
        }

        return result;
    }

    /// <summary>按执行器名找到持有该 JobDetail 的调度器（跨两套调度器逐个探测）</summary>
    private async Task<(IScheduler Scheduler, string Name)> ResolveForExecutorAsync(string executorName,
        CancellationToken ct)
    {
        foreach (var (scheduler, name) in await ResolveAllAsync(ct))
        {
            var keys = await scheduler.GetJobKeys(GroupMatcher<JobKey>.AnyGroup(), ct);
            if (keys.Any(key => string.Equals(key.Name, executorName, StringComparison.OrdinalIgnoreCase)))
            {
                return (scheduler, name);
            }
        }

        throw new KeyNotFoundException(
            $"执行器 {executorName} 尚未注册到任何调度器，请确认对应执行端已启动并完成注册");
    }

    private async Task<(IScheduler Scheduler, string Name)> ResolveForJobAsync(string name, string group,
        CancellationToken ct)
    {
        var key = new JobKey(name, group);
        foreach (var (scheduler, schedulerName) in await ResolveAllAsync(ct))
        {
            if (await scheduler.Exists(key, ct))
            {
                return (scheduler, schedulerName);
            }
        }

        throw new KeyNotFoundException(
            $"调度器中没有任务 {key.Name}（分组 {key.Group}），请确认对应执行端已启动并完成注册");
    }

    /// <summary>按执行器名解析 JobKey（JobKey.Name 即执行器名；跨分组取唯一同名任务）</summary>
    private static async Task<JobKey> ResolveJobKeyAsync(IScheduler scheduler, JobExecutorDescriptor descriptor,
        CancellationToken ct)
    {
        var keys = await scheduler.GetJobKeys(GroupMatcher<JobKey>.AnyGroup(), ct);
        var byName = keys.FirstOrDefault(k => string.Equals(k.Name, descriptor.Name, StringComparison.OrdinalIgnoreCase));
        if (byName is not null)
        {
            return byName;
        }

        throw new KeyNotFoundException(
            $"执行器 {descriptor.Name} 尚未注册到调度器，请确认对应执行端已启动并完成注册");
    }
}

/// <summary>
/// 管理端调度器生命周期：创建并初始化全部具名调度器（主调度器 + 镜像），但**不启动**。
/// <para>
/// 管理端只做列表/触发/暂停等 RPC 操作；启动调度器会与执行端争抢到期触发器，造成同一任务双进程执行
/// （实测：Api 与 JobWorker 同时每 15s 执行 workflowTrigger）。Quartz 4.7.3 的
/// <c>AddQuartzHostedService(...AutoStart = false)</c> 在具名注册下不会阻止启动，故改为显式生命周期。
/// </para>
/// </summary>
internal sealed partial class ManageOnlySchedulerLifecycle(
    IServiceProvider services,
    IOptions<SchedulingOptions> options,
    IEnumerable<SchedulerMirror> mirrors,
    ILogger<ManageOnlySchedulerLifecycle> logger) : IHostedService
{
    private readonly List<IScheduler> _schedulers = [];

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var name in ResolveNames())
        {
            // GetScheduler 会创建并初始化调度器（含 AdoJobStore 表结构校验），但不触发任何触发器
            var factory = services.GetRequiredKeyedService<ISchedulerFactory>(name);
            var scheduler = await factory.GetScheduler(cancellationToken);
            _schedulers.Add(scheduler);
            var status = (await scheduler.GetStatus(cancellationToken)).ToString();
            Log.LogReady(logger, name, status);
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        foreach (var scheduler in _schedulers)
        {
            if (await scheduler.GetStatus(cancellationToken) != SchedulerStatus.Shutdown)
            {
                await scheduler.Shutdown(waitForJobsToComplete: true, cancellationToken);
            }
        }
    }

    /// <summary>主调度器 + 全部镜像调度器名（去重；镜像与主同名时只创建一次）</summary>
    private List<string> ResolveNames()
    {
        var names = new List<string> { options.Value.SchedulerName };
        foreach (var mirror in mirrors)
        {
            if (!names.Contains(mirror.Name, StringComparer.Ordinal))
            {
                names.Add(mirror.Name);
            }
        }

        return names;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "管理端调度器已创建（不启动）：{SchedulerName}，状态 {Status}")]
        public static partial void LogReady(ILogger logger, string schedulerName, string status);
    }
}