namespace MudAdmin.Platform.Scheduling.Composition;

/// <summary>
/// 合并执行端装配：在**一个进程**内装配多套物理隔离的具名调度器（每套 = 一个 <see cref="JobSchedulerRuntime"/> 切片）。
/// <para>
/// 设计目标（docs/需求说明-01-系统基础设施.md §9.5.3）：把「部署形态（几个进程）」与「调度器拓扑（几套调度器）」
/// 解耦——分开部署时各执行端各自调 <c>AddMudAdminScheduling</c>（一套/进程）；合并部署时调本方法在一个进程内
/// 装配 JobWorker + AiWorker 两套调度器。调度器拓扑、QRTZ 表集、执行器白名单、心跳角色全部保持不变，
/// 因此 Api 的只读镜像/聚合、运维页、任务归属对「分」与「合」两种形态零感知。
/// </para>
/// <para>
/// 与 <c>AddMudAdminScheduling</c> 的差异：注册表为全局并集（执行器名本就全局唯一），但每个切片的拓扑注册经
/// <see cref="JobSchedulerBootstrap.ApplyTopologyAsync"/> 的 <c>scopeExecutorNames</c> 限定到本切片执行器，
/// 避免把 A 切片的执行器误注册进 B 调度器。管理端模式（ManageOnly）不在本方法适用范围：合并执行端各切片都是执行端。
/// </para>
/// </summary>
public static class MultiSchedulerExtensions
{
    public static IServiceCollection AddMudAdminSchedulingMulti(this IServiceCollection services,
        IConfiguration configuration, params JobSchedulerRuntime[] runtimes)
    {
        if (runtimes.Length == 0)
        {
            throw new ArgumentException("合并执行端至少需要一个调度切片", nameof(runtimes));
        }

        var parsed = new List<ParsedRuntime>(runtimes.Length);
        foreach (var runtime in runtimes)
        {
            var section = configuration.GetSection(runtime.SectionName);
            var options = section.Get<SchedulingOptions>() ?? new SchedulingOptions();
            // 任务清单唯一来源：切片节（宿主文件不再各抄一份 Jobs 数组）
            var jobsSection = configuration.GetSection(runtime.JobsSection);
            if (!jobsSection.Exists())
            {
                throw new InvalidOperationException(
                    $"调度切片 {runtime.JobsSection} 不存在：任务清单必须声明在 appsettings.Shared.json 的 SchedulingSlices 中");
            }

            jobsSection.GetSection("Jobs").Bind(options.Jobs);
            if (options.Jobs.Count == 0)
            {
                throw new InvalidOperationException(
                    $"调度切片 {runtime.JobsSection}:Jobs 为空：切片清单丢失会让该执行端静默停摆，拒绝启动");
            }

            // 每个切片的配置独立校验：Cron/间隔/执行器名/触发器键问题在启动期暴露
            var validation = new SchedulingOptionsValidator().Validate(runtime.SectionName, options);
            if (validation.Failed)
            {
                throw new InvalidOperationException(
                    $"调度切片 {runtime.SectionName} 配置非法：{string.Join("；", validation.Failures ?? [])}");
            }

            var (connectionString, provider) = SchedulingAdoStore.Resolve(options, configuration);
            var useAdoStore = options.UseAdoStore && !string.IsNullOrWhiteSpace(connectionString);
            var sqliteAdoStore = useAdoStore && string.Equals(provider, "sqlite", StringComparison.OrdinalIgnoreCase);
            parsed.Add(new ParsedRuntime(runtime, options, connectionString, provider, useAdoStore, sqliteAdoStore));
        }

        // 全局执行器注册表：执行器名全局唯一（JobExecutorRegistry 构造即冲突校验），Job 类型统一注册进 DI。
        var allAssemblies = runtimes.SelectMany(static r => r.ExecutorAssemblies).Distinct().ToArray();
        var registry = new JobExecutorRegistry(allAssemblies);
        services.AddSingleton<IJobExecutorRegistry>(registry);
        foreach (var descriptor in registry.All.Values)
        {
            services.AddTransient(descriptor.JobType);
        }

        // 进程级调度语义组件（与调度器数量无关，注册一次）：重试 / MapReduce / 执行日志落库
        services.AddSingleton<IJobRetryPolicy, ExponentialBackoffJobRetryPolicy>();
        services.AddSingleton<IMapReduceExecutor, InProcessMapReduceExecutor>();
        services.AddScoped<IJobLogWriter, SysJobLogWriter>();

        // 主切片（首个切片）：默认 IOptions<SchedulingOptions> 指向它（供 QuartzSchemaInitializer 与外部非命名解析）
        var primary = parsed[0];
        services.Configure<SchedulingOptions>(configuration.GetSection(primary.Runtime.SectionName));
        services.PostConfigure<SchedulingOptions>(configured =>
        {
            configured.UseAdoStore = primary.UseAdoStore;
            configured.ConnectionString = primary.ConnectionString ?? string.Empty;
            configured.AdoProvider = primary.Provider;
        });

        // AdoJobStore 表结构自愈必须注册在任何 AddQuartzHostedService 之前：IHostedService 按注册顺序启动，
        // 缺表时先补建再初始化 Quartz（否则调度器先连库报 no such table）。一次枚举全部切片前缀一并补齐。
        if (primary.UseAdoStore)
        {
            services.AddSingleton<IHostedService>(sp => new QuartzSchemaInitializer(
                sp.GetRequiredService<IOptions<SchedulingOptions>>(),
                configuration,
                sp.GetRequiredService<ILogger<QuartzSchemaInitializer>>(),
                sp.GetServices<SchedulerMirror>()));
        }

        foreach (var p in parsed)
        {
            // 命名 Options：供运维诊断/扩展按名读取，避免与默认名（主切片）混淆
            services.Configure<SchedulingOptions>(p.Runtime.SectionName,
                configuration.GetSection(p.Runtime.SectionName));

            services.AddQuartz(p.Options.SchedulerName, q => QuartzStoreConfigurator.Configure(
                q, p.Options, p.ConnectionString, p.Provider, p.UseAdoStore, p.SqliteAdoStore, p.Options.TablePrefix));

            if (!p.Options.ManageOnly)
            {
                services.AddQuartzHostedService(p.Options.SchedulerName, o =>
                {
                    o.AutoStart = true;
                    o.WaitForJobsToComplete = true;
                });
            }

            var scope = ScanExecutorNames(p.Runtime.ExecutorAssemblies);
            services.AddSingleton<IHostedService>(sp => new ProfileSchedulerBootstrap(
                sp, p.Options, sp.GetRequiredService<IJobExecutorRegistry>(),
                sp.GetRequiredService<IOptions<DisplayOptions>>().Value, scope,
                sp.GetRequiredService<IServiceScopeFactory>(),
                sp.GetRequiredService<ILoggerFactory>(),
                sp.GetRequiredService<ILogger<ProfileSchedulerBootstrap>>()));

            // 供 QuartzSchemaInitializer 建表（枚举全部切片前缀）与旧聚合路径复用
            services.AddSingleton(new SchedulerMirror(p.Options.SchedulerName, p.Options.TablePrefix));
        }

        // 非键控 ISchedulerFactory 转发到主切片：容器校验与未标注 keyed 的构造函数都能解析
        if (!services.Any(static d => d.ServiceType == typeof(ISchedulerFactory) && d.ServiceKey is null))
        {
            services.AddSingleton(sp =>
                sp.GetRequiredKeyedService<ISchedulerFactory>(primary.Options.SchedulerName));
        }

        // 聚合管理端口：跨全部切片调度器合并列表、按执行器名路由触发/暂停
        var schedulerNames = parsed.Select(static p => p.Options.SchedulerName)
            .Distinct(StringComparer.Ordinal).ToList();
        var manageable = primary.UseAdoStore || !primary.Options.ManageOnly;
        services.AddSingleton<IJobScheduler>(sp => new AggregatingJobScheduler(
            sp, sp.GetRequiredService<IJobExecutorRegistry>(), schedulerNames, manageable));

        // 广播路由：与单执行端同构（InProcess 默认 / RabbitMQ 生产），合并后仍只挂一个订阅端按执行器名路由
        RegisterBroadcastRouter(services, primary.Options);
        if (parsed.All(static p => !p.Options.ManageOnly))
        {
            services.AddHostedService(sp => new MultiBroadcastSubscriptionService(
                sp.GetRequiredService<IBroadcastRouter>(),
                sp.GetRequiredService<IJobExecutorRegistry>(),
                sp, schedulerNames,
                sp.GetRequiredService<ILogger<MultiBroadcastSubscriptionService>>()));
        }

        RegisterHeartbeat(services, primary.Options, parsed);

        return services;
    }

    /// <summary>广播路由装配（与 <c>AddMudAdminScheduling</c> 的分支一致）。</summary>
    private static void RegisterBroadcastRouter(IServiceCollection services, SchedulingOptions primary)
    {
        if (primary.Broadcast.UseRabbitMq)
        {
            services.AddSingleton<RabbitMqBroadcastRouter>();
            services.AddSingleton<IBroadcastRouter>(sp => sp.GetRequiredService<RabbitMqBroadcastRouter>());
            services.AddHostedService(sp => sp.GetRequiredService<RabbitMqBroadcastRouter>());
            services.AddHealthChecks().AddCheck<RabbitMqHealthCheck>("rabbitmq", tags: ["ready"]);
        }
        else
        {
            services.AddSingleton<IBroadcastRouter, InProcessBroadcastRouter>();
        }
    }

    /// <summary>心跳装配：Redis 注册表下每切片各注册一条（worker / ai-worker），Single 下固定本机主切片。</summary>
    private static void RegisterHeartbeat(IServiceCollection services, SchedulingOptions primary,
        IReadOnlyList<ParsedRuntime> parsed)
    {
        if (string.Equals(primary.InstanceRegistry, "Redis", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<IInstanceRegistry, RedisInstanceRegistry>();
            foreach (var p in parsed)
            {
                var role = string.IsNullOrWhiteSpace(p.Options.InstanceRole) ? "worker" : p.Options.InstanceRole;
                var scheduling = p.Options;
                services.AddHostedService(sp => new ProfileInstanceHeartbeat(
                    sp.GetRequiredService<IInstanceRegistry>(), scheduling, role,
                    sp.GetRequiredService<ILogger<ProfileInstanceHeartbeat>>()));
            }
        }
        else
        {
            var role = string.IsNullOrWhiteSpace(primary.InstanceRole) ? "worker" : primary.InstanceRole;
            services.AddSingleton<IInstanceRegistry>(_ =>
                new SingleInstanceRegistry(primary.InstanceId, role, primary.InstanceRole));
        }
    }

    /// <summary>扫描一组程序集内的执行器名（[JobExecutor]），用于切片的拓扑归属范围。</summary>
    private static IReadOnlyCollection<string> ScanExecutorNames(IReadOnlyList<Assembly> assemblies)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var assembly in assemblies)
        {
            foreach (var type in assembly.GetTypes())
            {
                if (type.GetCustomAttribute<JobExecutorAttribute>() is { } attribute
                    && typeof(IJob).IsAssignableFrom(type) && !type.IsAbstract)
                {
                    names.Add(attribute.Name);
                }
            }
        }

        return names;
    }

    private sealed record ParsedRuntime(
        JobSchedulerRuntime Runtime,
        SchedulingOptions Options,
        string? ConnectionString,
        string Provider,
        bool UseAdoStore,
        bool SqliteAdoStore);
}