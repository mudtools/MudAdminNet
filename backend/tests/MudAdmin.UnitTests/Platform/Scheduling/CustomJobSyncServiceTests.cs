using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Platform.Scheduling.Hosting;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>
/// 收敛器失败路径测试（docs/PRD/调度中心自定义定时任务方案.md）：
/// 定义源读取抛异常时必须整体跳过本轮——异常上抛而不是当作空集合，
/// 否则 RemoveOrphansAsync 会把全部自定义触发器删光。
/// </summary>
public sealed class CustomJobSyncServiceTests : IAsyncDisposable
{
    private const string SchedulerName = "custom-sync-test";

    private readonly List<IAsyncDisposable> _disposables = [];

    [Fact]
    public async Task 定义源读取失败时应上抛并保留现有拓扑()
    {
        var (provider, scheduler) = await BuildProviderWithSchedulerAsync(new ThrowingDefinitionSource());
        var service = new CustomJobSyncService(provider.GetRequiredService<IServiceScopeFactory>(),
            SchedulerName, new MudAdmin.SharedKernel.Options.SchedulingOptions(), Registry(openExecutor: true), ["unitCleanExecutor"],
            Options.Create(new DisplayOptions()), NullLogger<CustomJobSyncService>.Instance);

        var triggerKey = new TriggerKey("custom-1-trigger", SchedulingConstants.CustomGroup);
        await scheduler.AddJob(
            JobBuilder.Create().OfType<UnitJob>()
                .WithIdentity(new JobKey("custom-1", SchedulingConstants.CustomGroup)).StoreDurably().Build(),
            new AddJobOptions { Replace = true }, CancellationToken.None);
        await scheduler.ScheduleTrigger(TriggerBuilder.Create().WithIdentity(triggerKey)
            .ForJob(new JobKey("custom-1", SchedulingConstants.CustomGroup))
            .WithSimpleSchedule(s => s.WithInterval(TimeSpan.FromMinutes(5)).RepeatForever()).Build(),
            TriggerConflict.Keep, CancellationToken.None);

        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => service.SyncOnceAsync(CancellationToken.None));

        Assert.NotNull(await scheduler.GetTrigger(triggerKey, CancellationToken.None));
    }

    [Fact]
    public void 连续失败应只记一条并在恢复后补一条()
    {
        var provider = BuildProvider();
        var logger = new CapturingLogger();
        var service = new CustomJobSyncService(provider.GetRequiredService<IServiceScopeFactory>(),
            SchedulerName, new MudAdmin.SharedKernel.Options.SchedulingOptions(), Registry(openExecutor: true), ["unitCleanExecutor"],
            Options.Create(new DisplayOptions()), logger);
        var failure = new InvalidOperationException("定义源不可用");

        service.MarkRoundFailed(failure);
        service.MarkRoundFailed(failure);

        Assert.Equal(1, logger.Messages.Count(
            static message => message.Contains("自定义任务收敛失败", StringComparison.Ordinal)));

        service.MarkRoundSucceeded();
        Assert.Contains(logger.Messages, static message => message.Contains("已恢复", StringComparison.Ordinal));

        // 恢复后再次失败属于新故障，需要重新上报，避免恢复后长时间无告警
        service.MarkRoundFailed(failure);
        Assert.Equal(2, logger.Messages.Count(
            static message => message.Contains("自定义任务收敛失败", StringComparison.Ordinal)));
    }

    private ServiceProvider BuildProvider()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var provider = services.BuildServiceProvider();
        _disposables.Add(provider);
        return provider;
    }

    private async Task<(ServiceProvider Provider, IScheduler Scheduler)> BuildProviderWithSchedulerAsync(
        ICustomJobDefinitionSource definitionSource)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(definitionSource);
        services.AddQuartz(SchedulerName, q =>
        {
            q.UseInMemoryStore();
            q.UseDefaultThreadPool(1);
        });
        var provider = services.BuildServiceProvider();
        _disposables.Add(provider);
        var scheduler = await provider.GetRequiredKeyedService<ISchedulerFactory>(SchedulerName)
            .GetScheduler(CancellationToken.None);
        await scheduler.Start(CancellationToken.None);
        return (provider, scheduler);
    }

    private static FakeRegistry Registry(bool openExecutor) => new(new JobExecutorDescriptor(
        "unitCleanExecutor", typeof(UnitJob), "mudadmin", "单元测试执行器")
    {
        CustomSchedulable = openExecutor
    });

    /// <summary>收集日志文本的测试 Logger（用于断言「首次失败 + 恢复」各一条）</summary>
    private sealed class CapturingLogger : ILogger<CustomJobSyncService>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
            => Messages.Add(formatter(state, exception));
    }

    /// <summary>定义源整体不可用：模拟数据库/读模型故障</summary>
    private sealed class ThrowingDefinitionSource : ICustomJobDefinitionSource
    {
        public Task<IReadOnlyList<CustomJobDefinitionSnapshot>> LoadAllAsync(CancellationToken cancellationToken)
            => throw new InvalidOperationException("定义源不可用");
    }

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

    public async ValueTask DisposeAsync()
    {
        foreach (var disposable in _disposables)
        {
            await disposable.DisposeAsync();
        }
    }
}
