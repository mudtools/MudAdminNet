namespace MudAdmin.Platform.Scheduling.Composition;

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

        // 4) Quartz 调度器（4.x builder API）：具名调度器，多执行端各自隔离触发器与 JobStore。
        //    store/线程池配置统一走 QuartzStoreConfigurator（与合并执行端共用，杜绝多方言 switch 分叉）。
        services.AddQuartz(options.SchedulerName, q =>
            QuartzStoreConfigurator.Configure(q, options, schedulerConnectionString, adoProvider,
                useAdoStore, sqliteAdoStore, options.TablePrefix));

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