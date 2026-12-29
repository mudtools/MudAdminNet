using System.Diagnostics;
using System.Globalization;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Quartz;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Extensions.Logging;
using Serilog.Formatting.Display;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Hosting.Observability;
using MudAdmin.Platform.Scheduling.Hosting;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Diagnostics;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>
/// 收敛器失败路径测试（docs/需求说明-01-系统基础设施.md）：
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

    [Fact]
    public async Task 后台收敛轮次应为收敛日志提供追踪ID()
    {
        var (provider, _) = await BuildProviderWithSchedulerAsync(new EmptyDefinitionSource());
        var logger = new CapturingLogger();
        var service = BuildService(provider, logger);
        using var listener = ListenPlatformActivities(out var activities);

        Assert.True(await service.ExecuteRoundAsync(CancellationToken.None));

        var sync = Assert.Single(activities, static a => a.OperationName == "custom.job.sync");
        Assert.NotEqual(default(ActivityTraceId), sync.TraceId);
        var convergence = Assert.Single(logger.Entries,
            static entry => entry.Message.Contains("自定义任务收敛完成", StringComparison.Ordinal));
        Assert.Equal(sync.TraceId, convergence.TraceId);
    }

    [Fact]
    public async Task 后台收敛失败日志也应携带同一追踪ID()
    {
        var (provider, _) = await BuildProviderWithSchedulerAsync(new ThrowingDefinitionSource());
        var logger = new CapturingLogger();
        var service = BuildService(provider, logger);
        using var listener = ListenPlatformActivities(out var activities);

        Assert.True(await service.ExecuteRoundAsync(CancellationToken.None));

        var sync = Assert.Single(activities, static a => a.OperationName == "custom.job.sync");
        var failure = Assert.Single(logger.Entries,
            static entry => entry.Message.Contains("自定义任务收敛失败", StringComparison.Ordinal));
        Assert.Equal(sync.TraceId, failure.TraceId);
        Assert.NotEqual(default(ActivityTraceId), failure.TraceId);
    }

    [Fact]
    public async Task Serilog输出模板应渲染收敛日志的追踪ID()
    {
        var (provider, _) = await BuildProviderWithSchedulerAsync(new EmptyDefinitionSource());
        var rendered = new List<string>();
        var formatter = new MessageTemplateTextFormatter(SerilogHostingExtensions.OutputTemplate,
            CultureInfo.InvariantCulture);
        using var serilog = new LoggerConfiguration()
            .MinimumLevel.Information()
            .Enrich.With<TraceIdEnricher>()
            .WriteTo.Sink(new DelegateSink(evt =>
            {
                using var writer = new StringWriter();
                formatter.Format(evt, writer);
                rendered.Add(writer.ToString());
            }))
            .CreateLogger();
        using var factory = new SerilogLoggerFactory(serilog, dispose: false);
        var service = BuildService(provider, factory.CreateLogger<CustomJobSyncService>());
        using var listener = ListenPlatformActivities(out var activities);

        Assert.True(await service.ExecuteRoundAsync(CancellationToken.None));

        var sync = Assert.Single(activities, static a => a.OperationName == "custom.job.sync");
        Assert.Contains(rendered,
            static line => line.Contains("自定义任务收敛完成", StringComparison.Ordinal)
                && !line.Contains("[] 自定义任务收敛完成", StringComparison.Ordinal));
        Assert.Contains(rendered,
            line => line.Contains($"[{sync.TraceId}] 自定义任务收敛完成", StringComparison.Ordinal));
    }

    private static CustomJobSyncService BuildService(ServiceProvider provider, ILogger<CustomJobSyncService> logger)
        => new(provider.GetRequiredService<IServiceScopeFactory>(), SchedulerName,
            new MudAdmin.SharedKernel.Options.SchedulingOptions(), Registry(openExecutor: true),
            ["unitCleanExecutor"], Options.Create(new DisplayOptions()), logger);

    private static ActivityListener ListenPlatformActivities(out List<Activity> activities)
    {
        activities = [];
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == TelemetryNames.PlatformActivitySource,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activities.Add
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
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

    /// <summary>收集日志文本与写入时 Activity 的测试 Logger</summary>
    private sealed class CapturingLogger : ILogger<CustomJobSyncService>
    {
        public List<string> Messages { get; } = [];

        public List<(string Message, ActivityTraceId TraceId)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var message = formatter(state, exception);
            Messages.Add(message);
            Entries.Add((message, Activity.Current?.TraceId ?? default));
        }
    }

    /// <summary>空定义源：验证无自定义任务时的收敛日志仍具备追踪 ID</summary>
    private sealed class EmptyDefinitionSource : ICustomJobDefinitionSource
    {
        public Task<IReadOnlyList<CustomJobDefinitionSnapshot>> LoadAllAsync(CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<CustomJobDefinitionSnapshot>>([]);
    }

    /// <summary>定义源整体不可用：模拟数据库/读模型故障</summary>
    private sealed class ThrowingDefinitionSource : ICustomJobDefinitionSource
    {
        public Task<IReadOnlyList<CustomJobDefinitionSnapshot>> LoadAllAsync(CancellationToken cancellationToken)
            => throw new InvalidOperationException("定义源不可用");
    }

    private sealed class DelegateSink(Action<LogEvent> onEvent) : ILogEventSink
    {
        public void Emit(LogEvent logEvent) => onEvent(logEvent);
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
