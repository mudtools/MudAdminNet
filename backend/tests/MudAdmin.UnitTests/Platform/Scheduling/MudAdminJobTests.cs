using System.Diagnostics;

using MudAdmin.Infrastructure.Abstractions.Scheduling;
using FreeSql;

using Microsoft.Extensions.Logging;

using NSubstitute;

using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Directories;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Platform.Scheduling.Broadcast;
using MudAdmin.Platform.Scheduling.Composition;
using MudAdmin.Platform.Scheduling.Execution;
using MudAdmin.Platform.Scheduling.Hosting;
using MudAdmin.Platform.Scheduling.Instances;
using MudAdmin.Platform.Scheduling.Jobs;
using MudAdmin.Platform.Scheduling.Management;
using MudAdmin.Platform.Scheduling.Persistence;
using MudAdmin.SharedKernel.Diagnostics;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>
/// 调度执行器基类测试（docs/需求说明-01-系统基础设施.md Sqlite 临时库）：
/// 成功/失败/取消的日志级别与异常传播（重试耗尽不再静默成功）、重试参数从 JobDataMap 读取、
/// 执行终态三路落 sys_job_log（含异常栈）、落库失败不影响任务结果。
/// </summary>
[Collection(SnowflakeIdTestSuite.Name)]
public sealed class MudAdminJobTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_job_{Guid.NewGuid():N}.db");
    private readonly IFreeSql _fsql;

    public MudAdminJobTests()
    {
        _fsql = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={_dbPath}")
            .UseAutoSyncStructure(false)
            .Build();
        _fsql.ConfigureCoreEntityMappings();
        _fsql.CodeFirst.SyncStructure<SysJobLog>();
        SnowflakeId.Initialize();
        AuditAop.Register(_fsql, TimeProvider.System);
    }

    public void Dispose()
    {
        _fsql.Dispose();
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
    }

    private sealed class WriterLogger(ILogger inner) : ILogger<SysJobLogWriter>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => inner.BeginScope(state);
        public bool IsEnabled(LogLevel logLevel) => inner.IsEnabled(logLevel);
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
            => inner.Log(logLevel, eventId, state, exception, formatter);
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }

    private sealed class TestJob(
        ILogger logger,
        IJobRetryPolicy retryPolicy,
        IJobLogWriter jobLogWriter,
        Func<IJobExecutionContext, CancellationToken, Task<JobExecutionResult>> core) : MudAdminJob(logger, retryPolicy, jobLogWriter)
    {
        protected override Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
            => core(context, ct);
    }

    private static IJobExecutionContext Context(JobDataMap? data = null)
    {
        // 缺省把重试间隔置 0：重试耗尽类用例仍需走完整重试路径，但不做真实指数退避等待
        // （默认 5s×3 级 ≈ 35s/例，全量门禁单此一项浪费约 140s）；显式传入的 interval 不受影响
        var map = data ?? new JobDataMap();
        if (!map.ContainsKey(MudAdminJob.RetryIntervalKey))
        {
            map[MudAdminJob.RetryIntervalKey] = "0";
        }

        var context = Substitute.For<IJobExecutionContext>();
        context.JobDetail.Returns(JobBuilder.Create<TestJob>().WithIdentity("test", "group").Build());
        context.MergedJobDataMap.Returns(map);
        context.FireInstanceId.Returns("fire-1");
        return context;
    }

    private TestJob Job(Func<IJobExecutionContext, CancellationToken, Task<JobExecutionResult>> core,
        ILogger? logger = null, IFreeSql? fsql = null)
    {
        var recording = logger ?? new RecordingLogger();
        return new(recording, new ExponentialBackoffJobRetryPolicy(),
            new SysJobLogWriter(new MonitorLogStore(fsql ?? _fsql), new WriterLogger(recording)), core);
    }

    [Fact]
    public async Task 成功应记开始与完成日志()
    {
        var logger = new RecordingLogger();
        var job = Job((_, _) => Task.FromResult(JobExecutionResult.Success()), logger);

        await job.Execute(Context());

        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Information && e.Message.Contains("任务开始"));
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Information && e.Message.Contains("任务完成"));
        Assert.DoesNotContain(logger.Entries, e => e.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task 重试耗尽仍失败应记错误并抛出()
    {
        var logger = new RecordingLogger();
        var job = Job((_, _) => Task.FromResult(JobExecutionResult.Failure("数据库不可用")), logger);

        var ex = await Assert.ThrowsAsync<JobExecutionException>(async () => await job.Execute(Context()));

        Assert.Contains("任务[test]执行失败: 数据库不可用", ex.Message);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Error && e.Message.Contains("任务失败"));
    }

    [Fact]
    public async Task 核心抛异常应转为失败结果并抛出()
    {
        var logger = new RecordingLogger();
        var job = Job((_, _) => throw new InvalidOperationException("连接超时"), logger);

        var ex = await Assert.ThrowsAsync<JobExecutionException>(async () => await job.Execute(Context()));

        Assert.Contains("连接超时", ex.Message);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Error);
    }

    [Fact]
    public async Task 执行期间应创建Activity并携带任务标签()
    {
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == TelemetryNames.PlatformActivitySource,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllDataAndRecorded
        };
        ActivitySource.AddActivityListener(listener);

        Activity? observed = null;
        var job = Job((_, _) =>
        {
            observed = Activity.Current;
            return Task.FromResult(JobExecutionResult.Success());
        });

        await job.Execute(Context());

        Assert.NotNull(observed);
        Assert.NotEqual(default(ActivityTraceId), observed.TraceId);
        Assert.Equal("test", observed.GetTagItem("job.name"));
        Assert.Equal("group", observed.GetTagItem("job.group"));
        Assert.Null(Activity.Current);
    }

    [Fact]
    public async Task 执行失败应将Activity标记为Error()
    {
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == TelemetryNames.PlatformActivitySource,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.AllDataAndRecorded
        };
        ActivitySource.AddActivityListener(listener);

        Activity? observed = null;
        var core = Job((_, _) =>
        {
            observed = Activity.Current;
            return Task.FromResult(JobExecutionResult.Failure("数据库不可用"));
        });

        await Assert.ThrowsAsync<JobExecutionException>(async () => await core.Execute(Context()));

        Assert.NotNull(observed);
        Assert.Equal(ActivityStatusCode.Error, observed.Status);
    }

    [Fact]
    public async Task 取消应记警告并抛出取消异常()
    {
        var logger = new RecordingLogger();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var job = Job((_, _) => throw new OperationCanceledException(cts.Token), logger);

        var ex = await Assert.ThrowsAsync<JobExecutionException>(async () => await job.Execute(Context(), cts.Token));

        Assert.Contains("被取消", ex.Message);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("任务取消"));
    }

    [Fact]
    public async Task 重试参数应从JobDataMap读取()
    {
        var data = new JobDataMap
        {
            { MudAdminJob.MaxRetryTimesKey, 3 },
            { MudAdminJob.RetryIntervalKey, 7 }
        };
        var policy = Substitute.For<IJobRetryPolicy>();
        policy.ExecuteAsync(Arg.Any<Func<CancellationToken, Task<JobExecutionResult>>>(),
                Arg.Any<int>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(JobExecutionResult.Success());
        var job = new TestJob(new RecordingLogger(), policy, new SysJobLogWriter(new MonitorLogStore(_fsql), Microsoft.Extensions.Logging.Abstractions.NullLogger<SysJobLogWriter>.Instance),
            (_, _) => Task.FromResult(JobExecutionResult.Success()));

        await job.Execute(Context(data));

        await policy.Received(1).ExecuteAsync(Arg.Any<Func<CancellationToken, Task<JobExecutionResult>>>(),
            3, TimeSpan.FromSeconds(7), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 成功应落执行日志()
    {
        var data = new JobDataMap
        {
            { MudAdminJob.ExecutorNameKey, "demoExecutor" },
            { MudAdminJob.JobParamsKey, "1,100" }
        };
        var job = Job((_, _) => Task.FromResult(JobExecutionResult.Success("处理完成")));

        await job.Execute(Context(data));

        var log = Assert.Single(await _fsql.Select<SysJobLog>().ToListAsync());
        Assert.True(log.JobLogId > 0); // 雪花主键由 AOP 填充
        Assert.Equal("test", log.JobName);
        Assert.Equal("group", log.JobGroup);
        Assert.Equal("demoExecutor", log.ExecutorName);
        Assert.Equal("1,100", log.JobParams);
        Assert.Equal("0", log.Status);
        Assert.Equal("处理完成", log.JobMessage);
        Assert.Null(log.ExceptionInfo);
        Assert.NotNull(log.StartTime);
        Assert.NotNull(log.StopTime);
        Assert.True(log.StopTime >= log.StartTime);
        Assert.True(log.CostTime >= 0);
    }

    [Fact]
    public async Task 失败应落失败执行日志()
    {
        var job = Job((_, _) => Task.FromResult(JobExecutionResult.Failure("数据库不可用")));

        await Assert.ThrowsAsync<JobExecutionException>(async () => await job.Execute(Context()));

        var log = Assert.Single(await _fsql.Select<SysJobLog>().ToListAsync());
        Assert.Equal("1", log.Status);
        Assert.Equal("数据库不可用", log.JobMessage);
    }

    [Fact]
    public async Task 核心异常应落失败日志并含异常信息()
    {
        var job = Job((_, _) => throw new InvalidOperationException("连接超时"));

        await Assert.ThrowsAsync<JobExecutionException>(async () => await job.Execute(Context()));

        // 重试策略把核心异常转为 Failure 结果（FromException），异常类型与消息进 job_message
        var log = Assert.Single(await _fsql.Select<SysJobLog>().ToListAsync());
        Assert.Equal("1", log.Status);
        Assert.Contains("InvalidOperationException", log.JobMessage);
        Assert.Contains("连接超时", log.JobMessage);
    }

    [Fact]
    public async Task 取消应落取消执行日志()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var job = Job((_, _) => throw new OperationCanceledException(cts.Token));

        await Assert.ThrowsAsync<JobExecutionException>(async () => await job.Execute(Context(), cts.Token));

        var log = Assert.Single(await _fsql.Select<SysJobLog>().ToListAsync());
        Assert.Equal("1", log.Status);
        Assert.Equal("任务被取消", log.JobMessage);
    }

    [Fact]
    public async Task 超长字段应按列宽截断()
    {
        var data = new JobDataMap { { MudAdminJob.JobParamsKey, new string('p', 3000) } };
        var job = Job((_, _) => Task.FromResult(JobExecutionResult.Success(new string('m', 800))));

        await job.Execute(Context(data));

        var log = Assert.Single(await _fsql.Select<SysJobLog>().ToListAsync());
        Assert.Equal(2000, log.JobParams!.Length);
        Assert.Equal(500, log.JobMessage!.Length);
    }

    [Fact]
    public async Task 落库失败不影响任务结果()
    {
        // 指向未建表的库：sys_job_log 不存在，Insert 必失败
        var brokenPath = Path.Combine(Path.GetTempPath(), $"mudadmin_job_broken_{Guid.NewGuid():N}.db");
        using var broken = new FreeSqlBuilder()
            .UseConnectionString(DataType.Sqlite, $"Data Source={brokenPath}")
            .UseAutoSyncStructure(false)
            .Build();
        broken.ConfigureCoreEntityMappings();
        var logger = new RecordingLogger();
        var job = Job((_, _) => Task.FromResult(JobExecutionResult.Success("照常完成")), logger, broken);

        await job.Execute(Context());

        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Error && e.Message.Contains("调度日志落库失败"));
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Information && e.Message.Contains("任务完成"));
        Assert.Empty(await _fsql.Select<SysJobLog>().ToListAsync());

        broken.Dispose();
        if (File.Exists(brokenPath))
        {
            File.Delete(brokenPath);
        }
    }
}