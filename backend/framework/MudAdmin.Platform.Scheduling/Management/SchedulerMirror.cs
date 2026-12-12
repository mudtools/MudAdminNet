namespace MudAdmin.Platform.Scheduling.Management;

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