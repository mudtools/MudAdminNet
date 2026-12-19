using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Platform.Scheduling.Hosting;

namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>
/// 系统任务拓扑写入测试（真实 Quartz RAMJobStore）：配置任务与 durable 登记、管理端模式、切片归属范围。
/// 重点守护 <see cref="JobDefinitionSpec"/> 收敛后展示名与重试覆盖不错位（漏传会把展示名回退成 JobKey）。
/// </summary>
public sealed class JobSchedulerTopologyTests : IAsyncDisposable
{
    private static readonly TimeZoneInfo UtcZone = TimeZoneInfo.Utc;

    private readonly List<IAsyncDisposable> _disposables = [];

    [Fact]
    public async Task 应注册配置任务与触发器并写入展示名和重试覆盖()
    {
        var scheduler = await CreateSchedulerAsync();
        var registry = Registry();
        var options = new MudAdmin.SharedKernel.Options.SchedulingOptions
        {
            Jobs =
            [
                new MudAdmin.SharedKernel.Options.JobScheduleOptions
                {
                    Name = "每日清理",
                    Type = "unitCleanExecutor",
                    Group = "mudadmin",
                    Cron = "0 0 3 * * ?",
                    Params = "{\"days\":30}",
                    MaxRetryTimes = 5,
                    RetryInterval = 9
                }
            ]
        };

        await JobSchedulerBootstrap.ApplyTopologyAsync(Context(scheduler, registry, options), CancellationToken.None);

        var key = new JobKey("unitCleanExecutor", "mudadmin");
        var detail = await scheduler.GetJobDetail(key, CancellationToken.None);
        Assert.NotNull(detail);
        Assert.Equal("每日清理", detail!.JobDataMap.GetString(MudAdminJob.DisplayNameKey));
        Assert.Equal("{\"days\":30}", detail.JobDataMap.GetString(MudAdminJob.JobParamsKey));
        Assert.Equal("5", detail.JobDataMap.GetString(MudAdminJob.MaxRetryTimesKey));
        Assert.Equal("9", detail.JobDataMap.GetString(MudAdminJob.RetryIntervalKey));

        var trigger = await scheduler.GetTrigger(new TriggerKey("每日清理-trigger", "mudadmin"), CancellationToken.None);
        Assert.NotNull(trigger);
    }

    [Fact]
    public async Task 未配置的执行器应登记为持久任务且不建触发器()
    {
        var scheduler = await CreateSchedulerAsync();
        var registry = Registry();

        await JobSchedulerBootstrap.ApplyTopologyAsync(
            Context(scheduler, registry, new MudAdmin.SharedKernel.Options.SchedulingOptions()), CancellationToken.None);

        var key = new JobKey("unitCleanExecutor", "mudadmin");
        var detail = await scheduler.GetJobDetail(key, CancellationToken.None);
        Assert.NotNull(detail);
        Assert.Equal("unitCleanExecutor", detail!.JobDataMap.GetString(MudAdminJob.DisplayNameKey));
        Assert.Empty(await scheduler.GetTriggersOfJob(key, CancellationToken.None));
    }

    [Fact]
    public async Task 管理端模式应只登记任务不创建触发器()
    {
        var scheduler = await CreateSchedulerAsync();
        var registry = Registry();
        var options = new MudAdmin.SharedKernel.Options.SchedulingOptions
        {
            ManageOnly = true,
            Jobs =
            [
                new MudAdmin.SharedKernel.Options.JobScheduleOptions
                {
                    Name = "每日清理",
                    Type = "unitCleanExecutor",
                    Group = "mudadmin",
                    Cron = "0 0 3 * * ?"
                }
            ]
        };

        await JobSchedulerBootstrap.ApplyTopologyAsync(Context(scheduler, registry, options), CancellationToken.None);

        Assert.NotNull(await scheduler.GetJobDetail(new JobKey("unitCleanExecutor", "mudadmin"), CancellationToken.None));
        Assert.Empty(await scheduler.GetTriggerKeys(
            GroupMatcher<TriggerKey>.GroupEquals("mudadmin"), CancellationToken.None));
    }

    [Fact]
    public async Task 切片作用域外的执行器不应被本调度器登记()
    {
        var scheduler = await CreateSchedulerAsync();
        var registry = Registry();

        await JobSchedulerBootstrap.ApplyTopologyAsync(
            Context(scheduler, registry, new MudAdmin.SharedKernel.Options.SchedulingOptions(), ["otherExecutor"]),
            CancellationToken.None);

        Assert.Null(await scheduler.GetJobDetail(new JobKey("unitCleanExecutor", "mudadmin"), CancellationToken.None));
    }

    /// <summary>拓扑写入上下文：单测取 UTC 时区、空日志。</summary>
    private static TopologyContext Context(IScheduler scheduler, IJobExecutorRegistry registry,
        MudAdmin.SharedKernel.Options.SchedulingOptions options, IReadOnlyCollection<string>? scopeExecutorNames = null)
        => new(scheduler, registry, options, UtcZone, NullLogger.Instance, scopeExecutorNames);

    /// <summary>真实 RAMJobStore 调度器（与宿主同一条 AddQuartz + UseInMemoryStore 装配）。</summary>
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

    private static FakeRegistry Registry() => new(new JobExecutorDescriptor(
        "unitCleanExecutor", typeof(UnitJob), "mudadmin", "单元测试执行器"));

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

    private sealed class UnitJob : IJob
    {
        public ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
            => ValueTask.CompletedTask;
    }
}
