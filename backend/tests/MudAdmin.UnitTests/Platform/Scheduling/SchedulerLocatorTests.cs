using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Quartz;

using MudAdmin.Platform.Scheduling.Management;

namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>
/// 跨具名调度器的统一探测（P2-6）：严格/宽松解析、按 JobKey 找持有者、按执行器名路由。
/// Quartz 读方法多为默认接口方法，替身不可靠，故一律使用真实 RAMJobStore。
/// </summary>
public sealed class SchedulerLocatorTests : IAsyncDisposable
{
    private readonly List<IAsyncDisposable> _disposables = [];

    [Fact]
    public async Task 严格解析返回全部调度器且缺失时抛错()
    {
        var (provider, _) = await CreateProviderAsync(["s1", "s2"]);

        var all = await new SchedulerLocator(provider, ["s1", "s2"]).ResolveAllAsync(CancellationToken.None);
        Assert.Equal(2, all.Count);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new SchedulerLocator(provider, ["s1", "missing"]).ResolveAllAsync(CancellationToken.None));
        Assert.Contains("missing", exception.Message);
    }

    [Fact]
    public async Task 宽松解析跳过未注册的调度器()
    {
        var (provider, _) = await CreateProviderAsync(["s1"]);

        var all = await new SchedulerLocator(provider, ["s1", "missing"]).TryResolveAllAsync(CancellationToken.None);

        var entry = Assert.Single(all);
        Assert.Equal("s1", entry.Name);
    }

    [Fact]
    public async Task 按任务键返回全部持有者()
    {
        var (provider, schedulers) = await CreateProviderAsync(["s1", "s2"]);
        var key = new JobKey("jobLogClean", "mudadmin");
        await AddJobAsync(schedulers["s1"], key);

        var holders = await new SchedulerLocator(provider, ["s1", "s2"]).FindHoldersAsync(key, CancellationToken.None);

        var holder = Assert.Single(holders);
        Assert.Equal("s1", holder.Name);
        Assert.Empty(await new SchedulerLocator(provider, ["s1", "s2"])
            .FindHoldersAsync(new JobKey("absent", "mudadmin"), CancellationToken.None));
    }

    [Fact]
    public async Task 按执行器名忽略大小写路由到所属调度器()
    {
        var (provider, schedulers) = await CreateProviderAsync(["s1", "s2"]);
        await AddJobAsync(schedulers["s2"], new JobKey("demoJob", "custom"));

        var target = await new SchedulerLocator(provider, ["s1", "s2"])
            .FindByExecutorNameAsync("DEMOJOB", CancellationToken.None);

        Assert.NotNull(target);
        Assert.Equal("s2", target.Value.Name);
        Assert.Null(await new SchedulerLocator(provider, ["s1", "s2"])
            .FindByExecutorNameAsync("missingJob", CancellationToken.None));
    }

    /// <summary>两个具名 RAMJobStore 切片：keyed ISchedulerFactory 与宿主装配同形</summary>
    private async Task<(IServiceProvider Provider, Dictionary<string, IScheduler> Schedulers)> CreateProviderAsync(
        string[] names)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        foreach (var name in names)
        {
            services.AddQuartz(name, q =>
            {
                q.UseInMemoryStore();
                q.UseDefaultThreadPool(1);
            });
        }

        var provider = services.BuildServiceProvider();
        _disposables.Add(provider);
        var schedulers = new Dictionary<string, IScheduler>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            var scheduler = await provider.GetRequiredKeyedService<ISchedulerFactory>(name)
                .GetScheduler(CancellationToken.None);
            await scheduler.Start(CancellationToken.None);
            schedulers[name] = scheduler;
        }

        return (provider, schedulers);
    }

    private static async Task AddJobAsync(IScheduler scheduler, JobKey key)
    {
        await scheduler.AddJob(
            JobBuilder.Create<ProbeJob>().WithIdentity(key).StoreDurably().Build(),
            new AddJobOptions { Replace = false }, CancellationToken.None);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var disposable in _disposables)
        {
            await disposable.DisposeAsync();
        }
    }

    private sealed class ProbeJob : IJob
    {
        public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }
}
