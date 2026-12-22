using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Platform.Scheduling.Broadcast;
using MudAdmin.Platform.Scheduling.Composition;
using MudAdmin.Platform.Scheduling.Execution;
using MudAdmin.Platform.Scheduling.Hosting;
using MudAdmin.Platform.Scheduling.Instances;
using MudAdmin.Platform.Scheduling.Jobs;
using MudAdmin.Platform.Scheduling.Management;
using MudAdmin.Platform.Scheduling.Persistence;
using MudAdmin.SharedKernel.Attributes;


using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>
/// 调度配置门禁：Scheduling:Jobs 启动校验（非法 Cron/重复键/负重试）、
/// 重试策略单一来源（特性声明 → 缺省值，显式 0 不被吞掉）。
/// </summary>
public class SchedulingConfigValidationTests
{
    private readonly SchedulingOptionsValidator _validator = new();

    [Fact]
    public void 合法配置应通过校验()
    {
        var result = _validator.Validate(null, new MudAdmin.SharedKernel.Options.SchedulingOptions
        {
            Jobs =
            [
                new JobScheduleOptions { Name = "a", Type = "jobA", Cron = "0 30 3 * * ?" },
                new JobScheduleOptions { Name = "b", Type = "jobB", IntervalSeconds = 30, Group = "workflow" }
            ]
        });

        Assert.True(result.Succeeded);
    }

    [Fact]
    public void 非法Cron应拒绝启动()
    {
        var result = _validator.Validate(null, new MudAdmin.SharedKernel.Options.SchedulingOptions
        {
            Jobs = [new JobScheduleOptions { Name = "a", Type = "jobA", Cron = "每天三点半" }]
        });

        Assert.True(result.Failed);
        Assert.Contains("Cron", result.FailureMessage);
    }

    [Fact]
    public void 同一执行器重复注册应拒绝()
    {
        var result = _validator.Validate(null, new MudAdmin.SharedKernel.Options.SchedulingOptions
        {
            Jobs =
            [
                new JobScheduleOptions { Name = "a", Type = "jobA", Group = "g1" },
                new JobScheduleOptions { Name = "b", Type = "jobA", Group = "g2" }
            ]
        });

        Assert.True(result.Failed);
        Assert.Contains("重复", result.FailureMessage);
    }

    [Fact]
    public void 触发器键重复应拒绝()
    {
        var result = _validator.Validate(null, new MudAdmin.SharedKernel.Options.SchedulingOptions
        {
            Jobs =
            [
                new JobScheduleOptions { Name = "same", Type = "jobA" },
                new JobScheduleOptions { Name = "same", Type = "jobB" }
            ]
        });

        Assert.True(result.Failed);
        Assert.Contains("触发器键重复", result.FailureMessage);
    }

    [Fact]
    public void 负重试与零间隔应拒绝()
    {
        var result = _validator.Validate(null, new MudAdmin.SharedKernel.Options.SchedulingOptions
        {
            Jobs =
            [
                new JobScheduleOptions { Name = "a", Type = "jobA", MaxRetryTimes = -1 },
                new JobScheduleOptions { Name = "b", Type = "jobB", RetryInterval = -5 },
                new JobScheduleOptions { Name = "c", Type = "jobC", IntervalSeconds = 0 }
            ]
        });

        Assert.True(result.Failed);
        Assert.Contains("MaxRetryTimes", result.FailureMessage);
        Assert.Contains("RetryInterval", result.FailureMessage);
        Assert.Contains("IntervalSeconds", result.FailureMessage);
    }

    [Fact]
    public void 节级与任务级非法字段应逐条命中错误文案()
    {
        var cases = new (string Label, MudAdmin.SharedKernel.Options.SchedulingOptions Options, string Expected)[]
        {
            ("InstanceId 缺失", new MudAdmin.SharedKernel.Options.SchedulingOptions { InstanceId = "" }, "InstanceId"),
            ("InstanceId 超长", new MudAdmin.SharedKernel.Options.SchedulingOptions { InstanceId = new string('x', 129) }, "InstanceId"),
            ("SchedulerName 缺失", new MudAdmin.SharedKernel.Options.SchedulingOptions { SchedulerName = "" }, "SchedulerName"),
            ("TablePrefix 非法", new MudAdmin.SharedKernel.Options.SchedulingOptions { TablePrefix = "1abc" }, "TablePrefix"),
            ("ThreadCount 越界", new MudAdmin.SharedKernel.Options.SchedulingOptions { ThreadCount = 0 }, "ThreadCount=0"),
            ("任务类型缺失", new MudAdmin.SharedKernel.Options.SchedulingOptions { Jobs = [new JobScheduleOptions { Name = "n" }] }, ".Type"),
            ("任务名缺失", new MudAdmin.SharedKernel.Options.SchedulingOptions { Jobs = [new JobScheduleOptions { Type = "jobA" }] }, ".Name"),
            ("名称超长",
                new MudAdmin.SharedKernel.Options.SchedulingOptions
                {
                    Jobs =
                    [
                        new JobScheduleOptions
                        {
                            Name = "n", Type = new string('t', 129), Group = new string('g', 65)
                        }
                    ]
                },
                "超长")
        };

        foreach (var (label, options, expected) in cases)
        {
            var result = _validator.Validate(null, options);
            Assert.True(result.Failed, label);
            Assert.Contains(expected, result.FailureMessage);
        }
    }

    [Fact]
    public void 执行器特性重试声明应进入注册表且缺省回退()
    {
        var declared = JobExecutorRegistry.CreateDescriptor(
            new JobExecutorAttribute("probe-zero-retry") { MaxRetryTimes = 0, RetryInterval = 7 },
            typeof(RetryProbeJob));
        Assert.Equal(0, declared.MaxRetryTimes);
        Assert.Equal(7, declared.RetryInterval);

        var fallback = JobExecutorRegistry.CreateDescriptor(
            new JobExecutorAttribute("probe-default-retry"), typeof(RetryProbeJob));
        Assert.Equal(JobRetryDefaults.MaxRetryTimes, fallback.MaxRetryTimes);
        Assert.Equal(JobRetryDefaults.RetryInterval, fallback.RetryInterval);
    }

    [Theory]
    [InlineData("0", 0, 5)]
    [InlineData("2", 2, 5)]
    [InlineData("abc", 3, 5)]
    [InlineData("-1", 3, 5)]
    public async Task 执行期重试参数应可解析且保留显式零(string rawRetries, int expectedRetries, int expectedInterval)
    {
        var policy = Substitute.For<IJobRetryPolicy>();
        var capturedRetries = -1;
        var capturedInterval = TimeSpan.Zero;
        policy.ExecuteAsync(Arg.Any<Func<CancellationToken, Task<JobExecutionResult>>>(), Arg.Any<int>(),
                Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                capturedRetries = call.ArgAt<int>(1);
                capturedInterval = call.ArgAt<TimeSpan>(2);
                return Task.FromResult(JobExecutionResult.Success());
            });

        var writer = Substitute.For<IJobLogWriter>();
        var job = new RetryProbeJob(policy, writer);
        var context = Substitute.For<IJobExecutionContext>();
        context.JobDetail.Returns(JobBuilder.Create<RetryProbeJob>().WithIdentity("probe", "mudadmin").Build());
        context.MergedJobDataMap.Returns(new JobDataMap
        {
            [MudAdminJob.MaxRetryTimesKey] = rawRetries,
            [MudAdminJob.RetryIntervalKey] = "5"
        });

        await job.Execute(context);

        Assert.Equal(expectedRetries, capturedRetries);
        Assert.Equal(TimeSpan.FromSeconds(expectedInterval), capturedInterval);
    }

    [Fact]
    public void 合并执行端调度切片不存在应拒绝启动()
    {
        var configuration = new ConfigurationBuilder().Build();
        var runtime = new JobSchedulerRuntime("Scheduling", "SchedulingSlices:Job", [typeof(RetryProbeJob).Assembly]);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddMudAdminSchedulingMulti(configuration, runtime));

        Assert.Contains("不存在", exception.Message);
    }

    [Fact]
    public void 合并执行端调度切片为空应拒绝启动()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SchedulingSlices:Job:Marker"] = "present"
            })
            .Build();
        var runtime = new JobSchedulerRuntime("Scheduling", "SchedulingSlices:Job", [typeof(RetryProbeJob).Assembly]);

        var exception = Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddMudAdminSchedulingMulti(configuration, runtime));

        Assert.Contains("为空", exception.Message);
    }

    private sealed class RetryProbeJob : MudAdminJob
    {
        public RetryProbeJob(IJobRetryPolicy retryPolicy, IJobLogWriter jobLogWriter)
            : base(NullLogger<RetryProbeJob>.Instance, retryPolicy, jobLogWriter)
        {
        }

        protected override Task<JobExecutionResult> ExecuteCoreAsync(IJobExecutionContext context, CancellationToken ct)
            => Task.FromResult(JobExecutionResult.Success());
    }
}
