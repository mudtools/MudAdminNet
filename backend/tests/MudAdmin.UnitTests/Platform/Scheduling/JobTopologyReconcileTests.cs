using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Quartz;

using MudAdmin.Platform.Scheduling.Hosting;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>
/// 系统任务期望态对账回归（docs/PRD/调度中心自定义定时任务方案.md）：
/// custom 分组的触发器必须整体跳过，否则每次执行端启动都会把刚物化的自定义触发器删光；
/// 系统分组内过期触发器仍按命名约定清理，期望集合内的触发器不动。
/// </summary>
public sealed class JobTopologyReconcileTests : IAsyncDisposable
{
    private readonly List<IAsyncDisposable> _disposables = [];

    [Fact]
    public async Task 对账不应删除custom分组触发器但应清理系统过期触发器()
    {
        var scheduler = await CreateSchedulerAsync();

        // 自定义分组：模拟同步器已物化的任务与触发器
        var customKey = new JobKey("custom-1", "custom");
        await scheduler.AddJob(
            JobBuilder.Create().OfType<UnitJob>().WithIdentity(customKey).StoreDurably().Build(),
            new AddJobOptions { Replace = true }, CancellationToken.None);
        await scheduler.ScheduleTrigger(TriggerBuilder.Create()
            .WithIdentity("custom-1-trigger", "custom").ForJob(customKey)
            .WithSimpleSchedule(s => s.WithInterval(TimeSpan.FromMinutes(5)).RepeatForever()).Build(),
            TriggerConflict.Keep, CancellationToken.None);

        // 系统分组：期望内触发器 + 过期触发器 + 非约定命名触发器
        var systemKey = new JobKey("sysJob", "mudadmin");
        await scheduler.AddJob(
            JobBuilder.Create().OfType<UnitJob>().WithIdentity(systemKey).StoreDurably().Build(),
            new AddJobOptions { Replace = true }, CancellationToken.None);
        await scheduler.ScheduleTrigger(TriggerBuilder.Create()
            .WithIdentity("sysJob-trigger", "mudadmin").ForJob(systemKey)
            .WithSimpleSchedule(s => s.WithInterval(TimeSpan.FromHours(1)).RepeatForever()).Build(),
            TriggerConflict.Keep, CancellationToken.None);
        await scheduler.ScheduleTrigger(TriggerBuilder.Create()
            .WithIdentity("sysJob-legacy-trigger", "mudadmin").ForJob(systemKey)
            .WithSimpleSchedule(s => s.WithInterval(TimeSpan.FromHours(2)).RepeatForever()).Build(),
            TriggerConflict.Keep, CancellationToken.None);
        await scheduler.ScheduleTrigger(TriggerBuilder.Create()
            .WithIdentity("sysJob-manual", "mudadmin").ForJob(systemKey)
            .WithSimpleSchedule(s => s.WithInterval(TimeSpan.FromHours(3)).RepeatForever()).Build(),
            TriggerConflict.Keep, CancellationToken.None);

        await JobTopology.ReconcileSystemTriggersAsync(scheduler,
            [new JobScheduleOptions { Name = "sysJob", Group = "mudadmin", Cron = "0 0 4 * * ?" }],
            NullLogger.Instance, CancellationToken.None);

        Assert.NotNull(await scheduler.GetTrigger(new TriggerKey("custom-1-trigger", "custom"), CancellationToken.None));
        Assert.NotNull(await scheduler.GetTrigger(new TriggerKey("sysJob-trigger", "mudadmin"), CancellationToken.None));
        Assert.Null(await scheduler.GetTrigger(new TriggerKey("sysJob-legacy-trigger", "mudadmin"), CancellationToken.None));
        Assert.NotNull(await scheduler.GetTrigger(new TriggerKey("sysJob-manual", "mudadmin"), CancellationToken.None));
    }

    [Fact]
    public async Task 对账不得触碰手动触发默认组()
    {
        var scheduler = await CreateSchedulerAsync();
        // 手动触发：默认组 + MT_ 键名（QuartzJobScheduler.IsManualTrigger 约定）
        var manualJob = new JobKey("manualOnce", TriggerKey.DefaultGroup);
        await scheduler.AddJob(
            JobBuilder.Create().OfType<UnitJob>().WithIdentity(manualJob).StoreDurably().Build(),
            new AddJobOptions { Replace = true }, CancellationToken.None);
        await scheduler.ScheduleTrigger(TriggerBuilder.Create()
            .WithIdentity("MT_manual-1", TriggerKey.DefaultGroup).ForJob(manualJob)
            .WithSimpleSchedule(s => s.WithInterval(TimeSpan.FromMinutes(10)).RepeatForever()).Build(),
            TriggerConflict.Keep, CancellationToken.None);

        await JobTopology.ReconcileSystemTriggersAsync(scheduler, [], NullLogger.Instance, CancellationToken.None);

        Assert.NotNull(await scheduler.GetTrigger(
            new TriggerKey("MT_manual-1", TriggerKey.DefaultGroup), CancellationToken.None));
    }

    private async Task<IScheduler> CreateSchedulerAsync()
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
        return scheduler;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var disposable in _disposables)
        {
            await disposable.DisposeAsync();
        }
    }

    private sealed class UnitJob : IJob
    {
        public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
            => ValueTask.CompletedTask;
    }
}
