namespace MudAdmin.Platform.Scheduling.Management;

/// <summary>
/// 跨具名调度器的统一探测：按名解析键控 ISchedulerFactory，并集中「按执行器名 / 按 JobKey 找持有调度器」的判定。
/// 聚合管理端口与合并执行端广播订阅共用本类；未找到时的报错语义仍由各调用方保留。
/// </summary>
public sealed class SchedulerLocator(IServiceProvider services, IReadOnlyList<string> schedulerNames)
{
    /// <summary>全部已注册调度器；任一缺失即抛（管理端口要求完整视图）</summary>
    public Task<IReadOnlyList<(IScheduler Scheduler, string Name)>> ResolveAllAsync(CancellationToken ct)
        => ResolveCoreAsync(throwIfMissing: true, ct);

    /// <summary>宽松解析：跳过未注册的调度器（广播订阅端不因单个切片缺失而整体失败）</summary>
    public Task<IReadOnlyList<(IScheduler Scheduler, string Name)>> TryResolveAllAsync(CancellationToken ct)
        => ResolveCoreAsync(throwIfMissing: false, ct);

    /// <summary>持有指定任务的全部调度器（调用方按数量判重）</summary>
    public async Task<IReadOnlyList<(IScheduler Scheduler, string Name)>> FindHoldersAsync(JobKey key,
        CancellationToken ct)
    {
        var holders = new List<(IScheduler, string)>();
        foreach (var entry in await ResolveAllAsync(ct))
        {
            if (await entry.Scheduler.Exists(key, ct))
            {
                holders.Add(entry);
            }
        }

        return holders;
    }

    /// <summary>按执行器名找首个持有同名任务的调度器（忽略大小写）；未找到返回 null</summary>
    public async Task<(IScheduler Scheduler, string Name)?> FindByExecutorNameAsync(string executorName,
        CancellationToken ct)
    {
        foreach (var entry in await TryResolveAllAsync(ct))
        {
            var keys = await entry.Scheduler.GetJobKeys(GroupMatcher<JobKey>.AnyGroup(), ct);
            if (keys.Any(key => JobKeyLocator.NameMatches(key, executorName)))
            {
                return entry;
            }
        }

        return null;
    }

    private async Task<IReadOnlyList<(IScheduler Scheduler, string Name)>> ResolveCoreAsync(bool throwIfMissing,
        CancellationToken ct)
    {
        var result = new List<(IScheduler, string)>(schedulerNames.Count);
        foreach (var name in schedulerNames)
        {
            // 未注册的键控服务用 GetKeyedService 判空：宽松模式要能跳过，而不是被 DI 直接抛错截断
            var factory = services.GetKeyedService<ISchedulerFactory>(name);
            var scheduler = factory is null ? null : await factory.LookupScheduler(name, ct);
            if (scheduler is null)
            {
                if (throwIfMissing)
                {
                    throw new InvalidOperationException($"未找到调度器 {name}：本端 Quartz 未注册或名称不匹配");
                }

                continue;
            }

            result.Add((scheduler, name));
        }

        return result;
    }
}
