namespace MudAdmin.Platform.Scheduling.Management;

/// <summary>
/// JobKey 解析唯一实现：按执行器名（忽略大小写）跨分组定位任务。
/// 单调度器与聚合调度器的「按名找任务」共用本类，避免两处各写一份同名扫描。
/// </summary>
internal static class JobKeyLocator
{
    /// <summary>判断 JobKey.Name 是否即该执行器名</summary>
    public static bool NameMatches(JobKey key, string executorName)
        => string.Equals(key.Name, executorName, StringComparison.OrdinalIgnoreCase);

    /// <summary>在单个调度器内按执行器名解析 JobKey，未注册抛 KeyNotFoundException（提示执行端未启动/未同步）</summary>
    public static async Task<JobKey> ResolveByExecutorNameAsync(IScheduler scheduler, string executorName,
        CancellationToken ct)
    {
        var keys = await scheduler.GetJobKeys(GroupMatcher<JobKey>.AnyGroup(), ct);
        foreach (var key in keys)
        {
            if (NameMatches(key, executorName))
            {
                return key;
            }
        }

        throw new KeyNotFoundException(
            $"执行器 {executorName} 尚未注册到调度器，请确认对应执行端已启动并完成注册");
    }
}
