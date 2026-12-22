using Quartz;

namespace MudAdmin.Platform.Scheduling.Composition;

/// <summary>
/// Quartz 存储与线程池配置的唯一实现：单执行端宿主（<c>AddMudAdminScheduling</c>）与合并执行端
/// （<c>AddMudAdminSchedulingMulti</c>）共用同一份多方言 switch，避免各写一份导致方言/前缀漂移。
/// </summary>
internal static class QuartzStoreConfigurator
{
    /// <summary>
    /// 配置一个具名调度器的 JobStore（AdoJobStore 五方言 / RAMJobStore）与默认线程池。
    /// <paramref name="tablePrefix"/> 由调用方传入：单执行端用其自身 options.TablePrefix，
    /// 合并执行端的每个切片用各自的表前缀（QRTZ_ / QRTZ_AI_）。
    /// </summary>
    public static void Configure(IQuartzBuilder q, MudAdmin.SharedKernel.Options.SchedulingOptions options,
        string? connectionString, string adoProvider, bool useAdoStore, bool sqliteAdoStore, string tablePrefix)
    {
        if (useAdoStore)
        {
            q.UsePersistentStore(store =>
            {
                SchedulingDialects.ConfigureStore(store, adoProvider, connectionString ?? string.Empty);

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
    }
}