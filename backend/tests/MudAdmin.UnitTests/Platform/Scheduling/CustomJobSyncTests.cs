using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Platform.Scheduling.Hosting;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>
/// 自定义定时任务拓扑收敛测试（真实 Quartz RAMJobStore）：
/// 覆盖物化 / 仅手动 / 未开放跳过 / 孤儿清理 / 暂停态收敛五类行为。
/// </summary>
public sealed class CustomJobSyncTests : IAsyncDisposable
{
    private static readonly TimeZoneInfo UtcZone = TimeZoneInfo.Utc;

    private readonly List<IAsyncDisposable> _disposables = [];

    [Fact]
    public async Task 收敛应物化自定义任务与触发器并写入展示名()
    {
        var scheduler = await CreateSchedulerAsync();
        var registry = Registry(openExecutor: true);
        var definition = Definition(1, triggerType: "cron", cron: "0 0 3 * * ?");

        await CustomJobTopology.SyncOnceAsync(Context(scheduler, registry), [definition], CancellationToken.None);

        var detail = await scheduler.GetJobDetail(new JobKey("custom-1", "custom"), CancellationToken.None);
        Assert.NotNull(detail);
        Assert.Equal("每日清理", detail!.JobDataMap.GetString(MudAdminJob.DisplayNameKey));
        Assert.NotNull(await scheduler.GetTrigger(
            new TriggerKey("custom-1-trigger", "custom"), CancellationToken.None));
    }

    [Fact]
    public async Task 仅手动定义应物化任务但不建触发器()
    {
        var scheduler = await CreateSchedulerAsync();
        var registry = Registry(openExecutor: true);

        await CustomJobTopology.SyncOnceAsync(Context(scheduler, registry),
            [Definition(1, triggerType: "manual")], CancellationToken.None);

        Assert.NotNull(await scheduler.GetJobDetail(new JobKey("custom-1", "custom"),
            CancellationToken.None));
        var triggers = await scheduler.GetTriggersOfJob(new JobKey("custom-1", "custom"),
            CancellationToken.None);
        Assert.Empty(triggers);
    }

    [Fact]
    public async Task 未开放的执行器应跳过且不产生半生效任务()
    {
        var scheduler = await CreateSchedulerAsync();
        var registry = Registry(openExecutor: false);

        await CustomJobTopology.SyncOnceAsync(Context(scheduler, registry),
            [Definition(1, triggerType: "interval", intervalSeconds: 30)], CancellationToken.None);

        Assert.Null(await scheduler.GetJobDetail(new JobKey("custom-1", "custom"),
            CancellationToken.None));
    }

    [Fact]
    public async Task 作用域外的执行器定义不应被本调度器物化()
    {
        var scheduler = await CreateSchedulerAsync();
        var registry = Registry(openExecutor: true);
        var definition = Definition(1, triggerType: "cron", cron: "0 0 3 * * ?");

        // 合并执行端的注册表是全局并集：其它切片作用域内的定义不得被本调度器物化，
        // 否则同一业务任务会在两套调度器各执行一份
        await CustomJobTopology.SyncOnceAsync(Context(scheduler, registry, ["otherExecutor"]),
            [definition], CancellationToken.None);

        Assert.Null(await scheduler.GetJobDetail(new JobKey("custom-1", "custom"), CancellationToken.None));
        Assert.Empty(await scheduler.GetJobKeys(
            GroupMatcher<JobKey>.GroupEquals(SchedulingConstants.CustomGroup), CancellationToken.None));
    }

    [Fact]
    public async Task 定义删除后应收敛掉孤儿任务()
    {
        var scheduler = await CreateSchedulerAsync();
        var registry = Registry(openExecutor: true);

        await CustomJobTopology.SyncOnceAsync(Context(scheduler, registry),
            [Definition(1, triggerType: "cron", cron: "0 0 3 * * ?"),
             Definition(2, triggerType: "cron", cron: "0 0 4 * * ?")], CancellationToken.None);
        Assert.True(await scheduler.Exists(new JobKey("custom-2", "custom"), CancellationToken.None));

        await CustomJobTopology.SyncOnceAsync(Context(scheduler, registry),
            [Definition(1, triggerType: "cron", cron: "0 0 3 * * ?")], CancellationToken.None);

        Assert.False(await scheduler.Exists(new JobKey("custom-2", "custom"), CancellationToken.None));
    }

    [Fact]
    public async Task 暂停定义应收敛为暂停触发器并在恢复后回到正常()
    {
        var scheduler = await CreateSchedulerAsync();
        var registry = Registry(openExecutor: true);
        var triggerKey = new TriggerKey("custom-1-trigger", "custom");

        await CustomJobTopology.SyncOnceAsync(Context(scheduler, registry),
            [Definition(1, triggerType: "cron", cron: "0 0 3 * * ?", paused: true)], CancellationToken.None);
        Assert.Equal(TriggerState.Paused,
            await scheduler.GetTriggerState(triggerKey, CancellationToken.None));

        await CustomJobTopology.SyncOnceAsync(Context(scheduler, registry),
            [Definition(1, triggerType: "cron", cron: "0 0 3 * * ?", paused: false)], CancellationToken.None);
        Assert.Equal(TriggerState.Normal,
            await scheduler.GetTriggerState(triggerKey, CancellationToken.None));
    }

    [Fact]
    public async Task 计划等价再次收敛不应重排下次触发时间()
    {
        var scheduler = await CreateSchedulerAsync();
        var registry = Registry(openExecutor: true);
        var triggerKey = new TriggerKey("custom-1-trigger", "custom");
        var definition = Definition(1, triggerType: "cron", cron: "0 0 3 * * ?");

        await SyncOnceAsync(scheduler, registry, definition);
        // 幂等重入不得改动触发计划：下一次触发时间（相对同一基准）与触发器起点保持一致
        var first = (ICronTrigger?)await scheduler.GetTrigger(triggerKey, CancellationToken.None);
        var probeAt = DateTimeOffset.UtcNow;
        var firstNext = first!.GetFireTimeAfter(probeAt);

        await SyncOnceAsync(scheduler, registry, definition);
        var second = (ICronTrigger?)await scheduler.GetTrigger(triggerKey, CancellationToken.None);
        var secondNext = second!.GetFireTimeAfter(probeAt);

        Assert.NotNull(firstNext);
        Assert.Equal(firstNext, secondNext);
    }

    [Fact]
    public async Task 计划变更应收换为最新表达式()
    {
        var scheduler = await CreateSchedulerAsync();
        var registry = Registry(openExecutor: true);
        var triggerKey = new TriggerKey("custom-1-trigger", "custom");

        await SyncOnceAsync(scheduler, registry, Definition(1, triggerType: "cron", cron: "0 0 3 * * ?"));
        await SyncOnceAsync(scheduler, registry, Definition(1, triggerType: "cron", cron: "0 0 4 * * ?"));

        var trigger = (ICronTrigger?)await scheduler.GetTrigger(triggerKey, CancellationToken.None);
        Assert.NotNull(trigger);
        Assert.Equal("0 0 4 * * ?", trigger!.CronExpressionString);
    }

    private static async Task SyncOnceAsync(IScheduler scheduler, IJobExecutorRegistry registry,
        params CustomJobDefinitionSnapshot[] definitions)
        => await CustomJobTopology.SyncOnceAsync(Context(scheduler, registry), definitions, CancellationToken.None);

    /// <summary>拓扑写入上下文：单测只关心调度器与注册表，配置/时区/日志取默认值。</summary>
    private static TopologyContext Context(IScheduler scheduler, IJobExecutorRegistry registry,
        IReadOnlyCollection<string>? scopeExecutorNames = null)
        => new(scheduler, registry, new MudAdmin.SharedKernel.Options.SchedulingOptions(), UtcZone, NullLogger.Instance, scopeExecutorNames);

    /// <summary>
    /// 真实 RAMJobStore 调度器（与宿主同一条 AddQuartz + UseInMemoryStore 装配，
    /// 避免直接依赖 Quartz 内部工厂类型）。
    /// </summary>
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

    /// <summary>测试结束后释放调度器容器（必须在用例内保持存活，否则 Scheduler 会被提前 Shutdown）</summary>
    public async ValueTask DisposeAsync()
    {
        foreach (var disposable in _disposables)
        {
            await disposable.DisposeAsync();
        }
    }

    private static FakeRegistry Registry(bool openExecutor) => new(new JobExecutorDescriptor(
        "unitCleanExecutor", typeof(UnitCustomJob), "mudadmin", "单元测试执行器")
    {
        CustomSchedulable = openExecutor
    });

    private static CustomJobDefinitionSnapshot Definition(long jobId, string triggerType, string? cron = null,
        int? intervalSeconds = null, bool paused = false) =>
        new(jobId, $"custom-{jobId}", "每日清理", "unitCleanExecutor", triggerType, cron, intervalSeconds,
            null, null, null, paused);

    private sealed class FakeRegistry(JobExecutorDescriptor descriptor) : IJobExecutorRegistry
    {
        public IReadOnlyDictionary<string, JobExecutorDescriptor> All =>
            new Dictionary<string, JobExecutorDescriptor>(StringComparer.OrdinalIgnoreCase)
            {
                [descriptor.Name] = descriptor
            };

        public JobExecutorDescriptor? Resolve(string name) =>
            string.Equals(name, descriptor.Name, StringComparison.OrdinalIgnoreCase) ? descriptor : null;
    }

    private sealed class UnitCustomJob : IJob
    {
        public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
            => ValueTask.CompletedTask;
    }
}
