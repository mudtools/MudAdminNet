using System.Collections.Concurrent;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Platform.Scheduling.Management;

namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>
/// 手动触发拼装与 JobKey 解析的唯一来源（P0-3）：显式参数覆盖规则、缺省回退、大小写不敏感寻址。
/// Quartz 4.x 的 IScheduler 读方法多为默认接口方法（替身无法拦截），故触发链路一律用真实 RAMJobStore 验证。
/// </summary>
public sealed class TriggerJobDataAndLocatorTests : IAsyncDisposable
{
    private readonly List<IAsyncDisposable> _disposables = [];

    [Fact]
    public void 按执行器构造的触发数据只覆盖显式提供的键()
    {
        var descriptor = new JobExecutorDescriptor("jobLogClean", typeof(UnitJob), "mudadmin", null);

        var data = TriggerJobDataFactory.CreateForDescriptor(descriptor, "{\"days\":30}", "wf-1");

        Assert.Equal("jobLogClean", data.GetString(MudAdminJob.ExecutorNameKey));
        Assert.Equal("{\"days\":30}", data.GetString(MudAdminJob.JobParamsKey));
        Assert.Equal("wf-1", data.GetString(MudAdminJob.WfContextKey));
    }

    [Fact]
    public void 未提供的参数与上下文不写入触发数据()
    {
        var descriptor = new JobExecutorDescriptor("jobLogClean", typeof(UnitJob), "mudadmin", null);

        var data = TriggerJobDataFactory.CreateForDescriptor(descriptor, null, null);

        Assert.False(data.ContainsKey(MudAdminJob.JobParamsKey));
        Assert.False(data.ContainsKey(MudAdminJob.WfContextKey));
    }

    [Fact]
    public void 按任务键构造时执行器名优先取持久值()
    {
        var key = new JobKey("custom-515", "mudadmin");

        var withPersisted = TriggerJobDataFactory.CreateForKeyed("customRunner", key, "p", null);
        var withoutPersisted = TriggerJobDataFactory.CreateForKeyed(null, key, "p", null);

        Assert.Equal("customRunner", withPersisted.GetString(MudAdminJob.ExecutorNameKey));
        Assert.Equal("custom-515", withoutPersisted.GetString(MudAdminJob.ExecutorNameKey));
        Assert.Equal("p", withPersisted.GetString(MudAdminJob.JobParamsKey));
    }

    [Fact]
    public async Task 按执行器名解析任务键忽略大小写()
    {
        var (scheduler, _) = await CreateSchedulerAsync();
        await AddJobAsync(scheduler, new JobKey("jobLogClean", "mudadmin"));

        var resolved = await JobKeyLocator.ResolveByExecutorNameAsync(
            scheduler, "JOBLOGCLEAN", CancellationToken.None);

        Assert.Equal(new JobKey("jobLogClean", "mudadmin"), resolved);
    }

    [Fact]
    public async Task 执行器未注册时抛出可定位异常()
    {
        var (scheduler, _) = await CreateSchedulerAsync();

        var exception = await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            JobKeyLocator.ResolveByExecutorNameAsync(scheduler, "missingJob", CancellationToken.None));

        Assert.Contains("missingJob", exception.Message);
    }

    [Fact]
    public async Task 按任务键触发沿用持久执行器名并叠加显式参数()
    {
        var (scheduler, _) = await CreateSchedulerAsync();
        var key = new JobKey("custom-515", "mudadmin");
        await AddJobAsync(scheduler, key,
            new JobDataMap { [MudAdminJob.ExecutorNameKey] = "customRunner" });
        CaptureJob.Snapshots.Clear();

        await QuartzJobScheduler.TriggerByKeyOnSchedulerAsync(
            scheduler, key, "{\"x\":1}", null, CancellationToken.None);

        var merged = await WaitForSnapshotAsync();
        Assert.Equal("customRunner", merged.GetString(MudAdminJob.ExecutorNameKey));
        Assert.Equal("{\"x\":1}", merged.GetString(MudAdminJob.JobParamsKey));
    }

    [Fact]
    public async Task 按任务键触发在任务不存在时拒绝()
    {
        var (scheduler, _) = await CreateSchedulerAsync();
        var key = new JobKey("custom-515", "mudadmin");

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            QuartzJobScheduler.TriggerByKeyOnSchedulerAsync(scheduler, key, null, null, CancellationToken.None));
    }

    private static async Task AddJobAsync(IScheduler scheduler, JobKey key, JobDataMap? data = null)
    {
        var builder = JobBuilder.Create<CaptureJob>().WithIdentity(key);
        if (data is not null)
        {
            builder = builder.UsingJobData(data);
        }

        await scheduler.AddJob(builder.StoreDurably().Build(),
            new AddJobOptions { Replace = false }, CancellationToken.None);
    }

    private static async Task<JobDataMap> WaitForSnapshotAsync()
    {
        var deadline = Environment.TickCount64 + 5000;
        while (Environment.TickCount64 < deadline)
        {
            if (CaptureJob.Snapshots.TryDequeue(out var snapshot))
            {
                return snapshot;
            }

            await Task.Delay(20);
        }

        throw new TimeoutException("等待任务执行快照超时");
    }

    /// <summary>真实 RAMJobStore 调度器（与宿主同一条 AddQuartz + UseInMemoryStore 装配）</summary>
    private async Task<(IScheduler Scheduler, IServiceProvider Provider)> CreateSchedulerAsync()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddQuartz(q =>
        {
            q.UseInMemoryStore();
            q.UseDefaultThreadPool(1);
        });
        var provider = services.BuildServiceProvider();
        _disposables.Add(provider);
        var scheduler = await provider.GetRequiredService<ISchedulerFactory>().GetScheduler(CancellationToken.None);
        await scheduler.Start(CancellationToken.None);
        return (scheduler, provider);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var disposable in _disposables)
        {
            await disposable.DisposeAsync();
        }
    }

    private sealed class CaptureJob : IJob
    {
        /// <summary>最近一次执行的合并数据（同一时刻只有一个用例使用本类）</summary>
        internal static readonly ConcurrentQueue<JobDataMap> Snapshots = new();

        public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
        {
            Snapshots.Enqueue(context.MergedJobDataMap);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class UnitJob : IJob
    {
        public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
            => ValueTask.CompletedTask;
    }
}
