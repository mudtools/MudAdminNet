using System.Reflection;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Options;

using SchedulingOptions = MudAdmin.SharedKernel.Options.SchedulingOptions;

using MudAdmin.Platform.Health;
using MudAdmin.Platform.Scheduling.Semantics;

namespace MudAdmin.Platform.Scheduling;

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

/// <summary>
/// 单个切片的启动引导：为指定具名调度器注册本切片的 JobDetail/Trigger 与 durable job（scope 限定到本切片执行器）。
/// 与 <see cref="JobSchedulerBootstrap"/> 复用同一份 <see cref="JobSchedulerBootstrap.ApplyTopologyAsync"/>。
/// </summary>
internal sealed partial class ProfileSchedulerBootstrap(
    IServiceProvider services,
    SchedulingOptions scheduling,
    IJobExecutorRegistry registry,
    DisplayOptions display,
    IReadOnlyCollection<string> scopeExecutorNames,
    IServiceScopeFactory scopeFactory,
    ILoggerFactory loggerFactory,
    ILogger<ProfileSchedulerBootstrap> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var factory = services.GetRequiredKeyedService<ISchedulerFactory>(scheduling.SchedulerName);
        var scheduler = await factory.LookupScheduler(scheduling.SchedulerName, cancellationToken)
            ?? throw new InvalidOperationException($"未找到调度器 {scheduling.SchedulerName}：合并执行端装配未注册该切片");

        // misfire 落痕监听（每调度器各自一份）
        scheduler.ListenerManager.AddTriggerListener(
            new JobAuditTriggerListener(scopeFactory, loggerFactory.CreateLogger<JobAuditTriggerListener>()),
            [Matchers.AllTriggers()]);

        await JobSchedulerBootstrap.ApplyTopologyAsync(scheduler, registry, scheduling,
            manageOnly: scheduling.ManageOnly, display.Resolve(), logger, cancellationToken, scopeExecutorNames);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>
/// 合并执行端的广播接收端：订阅一次，按执行器名解析归属切片调度器后触发（避免把 A 切片执行器误触发到 B 调度器）。
/// </summary>
internal sealed partial class MultiBroadcastSubscriptionService(
    IBroadcastRouter router,
    IJobExecutorRegistry registry,
    IServiceProvider services,
    IReadOnlyList<string> schedulerNames,
    ILogger<MultiBroadcastSubscriptionService> logger) : IHostedService
{
    private IDisposable? _subscription;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _subscription = router.Subscribe(HandleAsync);
        Log.LogSubscribed(logger);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _subscription?.Dispose();
        return Task.CompletedTask;
    }

    private async Task HandleAsync(BroadcastMessage message, CancellationToken ct)
    {
        var descriptor = registry.Resolve(message.ExecutorName);
        if (descriptor is null)
        {
            Log.LogUnknownExecutor(logger, message.ExecutorName);
            return;
        }

        var scheduler = await FindSchedulerAsync(descriptor.Name, ct);
        if (scheduler is null)
        {
            Log.LogUnknownExecutor(logger, message.ExecutorName);
            return;
        }

        var data = new JobDataMap
        {
            [MudAdminJob.ExecutorNameKey] = descriptor.Name,
            [MudAdminJob.JobParamsKey] = message.JobParams ?? string.Empty,
            [MudAdminJob.WfContextKey] = message.WfContext ?? string.Empty,
            [MudAdminJob.MaxRetryTimesKey] = descriptor.MaxRetryTimes.ToString(System.Globalization.CultureInfo.InvariantCulture),
            [MudAdminJob.RetryIntervalKey] = descriptor.RetryInterval.ToString(System.Globalization.CultureInfo.InvariantCulture),
            [MudAdminJob.BroadcastDeliveredKey] = "true"
        };

        await scheduler.TriggerJob(new JobKey(descriptor.Name, descriptor.Group), data, ct);
        Log.LogDelivered(logger, descriptor.Name);
    }

    /// <summary>按执行器名找到持有该 JobDetail 的切片调度器（跨全部切片调度器逐个探测）</summary>
    private async Task<IScheduler?> FindSchedulerAsync(string executorName, CancellationToken ct)
    {
        foreach (var name in schedulerNames)
        {
            var factory = services.GetRequiredKeyedService<ISchedulerFactory>(name);
            var scheduler = await factory.LookupScheduler(name, ct);
            if (scheduler is null)
            {
                continue;
            }

            var keys = await scheduler.GetJobKeys(GroupMatcher<JobKey>.AnyGroup(), ct);
            if (keys.Any(key => string.Equals(key.Name, executorName, StringComparison.OrdinalIgnoreCase)))
            {
                return scheduler;
            }
        }

        return null;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "合并执行端广播接收端已订阅（按执行器名路由到所属切片调度器）")]
        public static partial void LogSubscribed(ILogger logger);

        [LoggerMessage(Level = LogLevel.Warning, Message = "广播消息指向不存在或未注册的执行器：{Executor}")]
        public static partial void LogUnknownExecutor(ILogger logger, string executor);

        [LoggerMessage(Level = LogLevel.Information, Message = "已接收广播任务并触发对应切片执行：{Executor}")]
        public static partial void LogDelivered(ILogger logger, string executor);
    }
}