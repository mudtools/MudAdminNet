namespace MudAdmin.Platform.Scheduling.Composition;

/// <summary>
/// 单切片与多切片装配共享的核心语义注册：重试、MapReduce、Cron 校验、调度日志、执行器 Job 类型与广播路由。
/// 这些端口与宿主角色（管理端 / 执行端）无关，必须只有一份实现来源，避免两处各写一份后静默漂移。
/// 宿主角色差异（实例注册表心跳、调度器切片、聚合管理端口）不在此收敛。
/// </summary>
internal static class SchedulingCoreRegistrations
{
    /// <summary>注册与宿主角色无关的调度语义端口，并把执行器 Job 类型注册为 Transient 供 Quartz JobFactory 解析。</summary>
    public static void AddSemantics(IServiceCollection services, IEnumerable<Type> jobTypes)
    {
        foreach (var jobType in jobTypes)
        {
            services.AddTransient(jobType);
        }

        services.AddSingleton<IJobRetryPolicy, ExponentialBackoffJobRetryPolicy>();
        services.AddSingleton<IMapReduceExecutor, InProcessMapReduceExecutor>();
        // Cron 语法校验端口：应用层命令处理器与同步器共用同一判据（不引用 Quartz）
        services.AddSingleton<ICronScheduleValidator, CronScheduleValidator>();
        services.AddScoped<IJobLogWriter, SysJobLogWriter>();
    }

    /// <summary>
    /// 广播路由装配：RabbitMQ 下连接管理器与路由各为单例，路由兼 HostedService，
    /// 保证订阅端与宿主管同一实例；IHostedService 必须先于订阅端注册。
    /// </summary>
    public static void AddBroadcast(IServiceCollection services, bool useRabbitMq)
    {
        if (!useRabbitMq)
        {
            services.AddSingleton<IBroadcastRouter, InProcessBroadcastRouter>();
            return;
        }

        services.AddSingleton<RabbitMqConnectionManager>();
        services.AddSingleton<RabbitMqBroadcastRouter>();
        services.AddSingleton<IBroadcastRouter>(sp => sp.GetRequiredService<RabbitMqBroadcastRouter>());
        services.AddHostedService(sp => sp.GetRequiredService<RabbitMqBroadcastRouter>());
        services.AddHealthChecks().AddCheck<RabbitMqHealthCheck>("rabbitmq", tags: ["ready"]);
    }
}
