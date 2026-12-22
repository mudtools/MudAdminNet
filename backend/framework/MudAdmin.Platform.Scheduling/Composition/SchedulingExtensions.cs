namespace MudAdmin.Platform.Scheduling.Composition;

/// <summary>
/// 调度装配入口：注册 Quartz 调度器、执行器注册表与自研语义（重试/广播/实例注册表/MapReduce）。
/// </summary>
public static class SchedulingExtensions
{
    /// <summary>装配调度能力；执行器程序集需显式传入</summary>
    public static IServiceCollection AddMudAdminScheduling(this IServiceCollection services,
        IConfiguration configuration,
        params Assembly[] executorAssemblies)
    {
        services.Configure<MudAdmin.SharedKernel.Options.SchedulingOptions>(configuration.GetSection("Scheduling"));
        // 启动即校验 Cron/间隔/键唯一性
        services.AddSingleton<IValidateOptions<MudAdmin.SharedKernel.Options.SchedulingOptions>, SchedulingOptionsValidator>();
        services.AddOptions<MudAdmin.SharedKernel.Options.SchedulingOptions>().ValidateOnStart();
        var options = configuration.GetSection("Scheduling").Get<MudAdmin.SharedKernel.Options.SchedulingOptions>() ?? new MudAdmin.SharedKernel.Options.SchedulingOptions();
        // 连接串优先 Scheduling:ConnectionString，未配置回落业务库
        var (schedulerConnectionString, adoProvider) = SchedulingAdoStore.Resolve(options, configuration);
        // 无连接串时回退 RAMJobStore，保证安装向导可启动（安装后重启自动切 Ado）
        var useAdoStore = options.UseAdoStore && !string.IsNullOrWhiteSpace(schedulerConnectionString);
        // SQLite 不支持 Quartz clustered，强制单机
        var sqliteAdoStore = useAdoStore && string.Equals(adoProvider, "sqlite", StringComparison.OrdinalIgnoreCase);
        options.UseAdoStore = useAdoStore;
        services.PostConfigure<MudAdmin.SharedKernel.Options.SchedulingOptions>(configured =>
        {
            configured.UseAdoStore = useAdoStore;
            configured.ConnectionString = schedulerConnectionString ?? string.Empty;
            // 回落业务库必须同步 provider，否则连接串方言不匹配
            configured.AdoProvider = adoProvider;
        });

        // 执行器程序集全部由宿主显式传入：平台清理任务只归属 JobWorker，无条件追加会让 AiWorker 重复执行
        var registry = new JobExecutorRegistry(executorAssemblies.Distinct());
        services.AddSingleton<IJobExecutorRegistry>(registry);

        // 核心语义与执行器 Job 类型（单/多切片共用同一份注册）
        SchedulingCoreRegistrations.AddSemantics(services,
            registry.All.Values.Select(static descriptor => descriptor.JobType));

        // 实例注册表：Redis = 多实例心跳；Single = 单机固定自身
        // 管理端也注册：运维页需看到 Api 与 Worker 两侧存活与角色
        if (string.Equals(options.InstanceRegistry, "Redis", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<IInstanceRegistry, RedisInstanceRegistry>();
            services.AddHostedService<SchedulingInstanceHeartbeat>();
        }
        else
        {
            var role = options.ManageOnly ? "api" : "worker";
            // 管理端角色固定 api；InstanceRole 只给执行端区分同类实例
            services.AddSingleton<IInstanceRegistry>(
                _ => new SingleInstanceRegistry(options.InstanceId, role,
                    options.ManageOnly ? null : options.InstanceRole));
        }
        // 以下为管理端专属端口：执行端（JobWorker/AiWorker）不得注册——其 Mediator 未登记
        // Monitor 查询处理器，即使注册也无法真正工作，只会制造「看似可解析」的陷阱
        // 触发计划解释端口：AI 预检与表单提示共用同一判据（Cron 未来触发时刻）
        services.AddSingleton<ISchedulePlanExplainer, SchedulePlanExplainer>();
        // 变更差异计算（字段差异 + 计划解释）：AI 预检与变更卡片共用同一判据
        services.AddSingleton<SchedulingChangeDiffer>();
        // C 层变更预检协作者：管理面可写 + 运行态寻址 + 领域不变量 + 参数契约收敛一处
        services.AddScoped<SchedulingMutationPrecheck>();
        // 调度 AI 工具门面：只读编排 + 写类预检；仅由 Api 宿主消费
        services.AddScoped<ISchedulingAiToolFacade, SchedulingAiToolFacade>();

        // 广播路由（共享装配）；IHostedService 必须先于 BroadcastSubscriptionService 注册
        SchedulingCoreRegistrations.AddBroadcast(services, options.Broadcast.UseRabbitMq);

        // 具名调度器；store/线程池统一走 QuartzStoreConfigurator
        services.AddQuartz(options.SchedulerName, q =>
            QuartzStoreConfigurator.Configure(q, options, schedulerConnectionString, adoProvider,
                useAdoStore, sqliteAdoStore, options.TablePrefix));

        // Quartz 4.x 具名注册为键控服务；补非键控转发，否则 ValidateOnBuild 解析失败
        if (!services.Any(static d => d.ServiceType == typeof(ISchedulerFactory) && d.ServiceKey is null))
        {
            services.AddSingleton(sp => sp.GetRequiredKeyedService<ISchedulerFactory>(options.SchedulerName));
        }

        // 表结构自愈必须注册在调度器之前（IHostedService 按注册顺序启动）；
        // 工厂注册允许镜像调度器指定自己的表前缀
        if (useAdoStore)
        {
            services.AddSingleton<IHostedService>(sp => new QuartzSchemaInitializer(
                sp.GetRequiredService<IOptions<MudAdmin.SharedKernel.Options.SchedulingOptions>>(),
                sp.GetRequiredService<IConfiguration>(),
                sp.GetRequiredService<ILogger<QuartzSchemaInitializer>>(),
                sp.GetServices<SchedulerMirror>()));
        }

        // 管理端只读写共享 JobStore，不启动调度器，避免双宿主重复执行；
        // 不能依赖 AutoStart=false：Quartz 4.7.3 具名注册仍会启动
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

        services.AddHostedService<JobSchedulerBootstrap>();

        // 仅执行宿主订阅 fanout
        if (!options.ManageOnly)
        {
            services.AddHostedService<BroadcastSubscriptionService>();
            // 自定义任务收敛器必须在引导之后启动（避免启动期竞争），且只在执行端运行；
            // 作用域取本端注册的全部执行器，与 Bootstrap 的 durable 登记范围保持一致
            services.AddSingleton<IHostedService>(sp => new CustomJobSyncService(
                sp.GetRequiredService<IServiceScopeFactory>(),
                options.SchedulerName,
                options,
                sp.GetRequiredService<IJobExecutorRegistry>(),
                registry.All.Keys.ToList(),
                sp.GetRequiredService<IOptions<DisplayOptions>>(),
                sp.GetRequiredService<ILogger<CustomJobSyncService>>()));
        }

        services.AddSingleton<IJobScheduler, QuartzJobScheduler>();

        return services;
    }
}