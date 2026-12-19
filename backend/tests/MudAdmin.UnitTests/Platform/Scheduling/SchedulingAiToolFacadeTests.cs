using Mediator;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.Monitor;
using MudAdmin.Platform.Scheduling.Ai;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>
/// 调度 AI 工具门面：诊断结果补充触发器 ERROR 规则、执行器目录携带扩展元数据。
/// </summary>
public sealed class SchedulingAiToolFacadeTests
{
    [Fact]
    public async Task 诊断命中触发器ERROR状态时补充error_state_detected规则()
    {
        var mediator = Substitute.For<IMediator>();
        var diagnosis = new JobDiagnosisVo(
            "job-a", "mudadmin", 24, 3, 1, 2, 66.7, null, null, null, [], [], 0, null,
            ["failure_rate_ge_50pct"]);
        // CA2012：NSubstitute 以“记录调用”方式配置返回值，不消费返回的 ValueTask，属框架约定
#pragma warning disable CA2012
        mediator.Send(Arg.Any<GetJobDiagnosisQuery>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult(diagnosis));
#pragma warning restore CA2012
        var scheduler = Substitute.For<IJobScheduler>();
        scheduler.GetJobsAsync(Arg.Any<CancellationToken>()).Returns(
        [
            new JobScheduleItem(
                Name: "job-a",
                Group: "mudadmin",
                ExecutorName: "job-a",
                Description: "说明",
                TriggerType: "cron",
                Cron: "0 0 3 * * ?",
                IntervalSeconds: null,
                NextFireTimeUtc: null,
                Paused: false,
                TriggerState: "ERROR")
        ]);
        var facade = CreateFacade(mediator, scheduler, Substitute.For<IJobExecutorRegistry>());

        var result = await facade.GetJobDiagnosisAsync("job-a", "mudadmin", 24, CancellationToken.None);

        Assert.Contains("failure_rate_ge_50pct", result.HintRules);
        Assert.Contains("error_state_detected", result.HintRules);
    }

    [Fact]
    public async Task 调度器不可用时诊断仍返回日志结果()
    {
        var mediator = Substitute.For<IMediator>();
        var diagnosis = new JobDiagnosisVo(
            "job-a", "mudadmin", 24, 1, 0, 1, 100, null, null, null, [], [], 0, null,
            ["no_success_in_window"]);
        // CA2012：NSubstitute 以“记录调用”方式配置返回值，不消费返回的 ValueTask，属框架约定
#pragma warning disable CA2012
        mediator.Send(Arg.Any<GetJobDiagnosisQuery>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult(diagnosis));
#pragma warning restore CA2012
        var scheduler = Substitute.For<IJobScheduler>();
        scheduler.GetJobsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<JobScheduleItem>>(
                new InvalidOperationException("调度器不可用")));
        var facade = CreateFacade(mediator, scheduler, Substitute.For<IJobExecutorRegistry>());

        var result = await facade.GetJobDiagnosisAsync("job-a", "mudadmin", 24, CancellationToken.None);

        Assert.Equal(diagnosis.HintRules, result.HintRules);
    }

    [Fact]
    public void 执行器目录返回分组参数契约与默认重试元数据()
    {
        var registry = Substitute.For<IJobExecutorRegistry>();
        var descriptor = new JobExecutorDescriptor("jobLogClean", typeof(object), "mudadmin", "清理调度日志")
        {
            CustomSchedulable = true,
            ParamsHint = "保留天数",
            ParamsRequired = false,
            ParamsSchema = "{\"type\":\"object\",\"additionalProperties\":false}",
            MaxRetryTimes = 3,
            RetryInterval = 5
        };
        registry.All.Returns(new Dictionary<string, JobExecutorDescriptor>(StringComparer.OrdinalIgnoreCase)
        {
            [descriptor.Name] = descriptor
        });
        var facade = CreateFacade(Substitute.For<IMediator>(), Substitute.For<IJobScheduler>(), registry);

        var executor = Assert.Single(facade.GetExecutorDirectoryAsync(null));

        Assert.Equal("jobLogClean", executor.Name);
        Assert.Equal("mudadmin", executor.Group);
        Assert.True(executor.CustomSchedulable);
        Assert.Equal(descriptor.ParamsSchema, executor.ParamsSchema);
        Assert.Equal(3, executor.MaxRetryTimes);
        Assert.Equal(5, executor.RetryInterval);
    }

    private static SchedulingAiToolFacade CreateFacade(IMediator mediator, IJobScheduler scheduler,
        IJobExecutorRegistry registry)
    {
        var changeDiffer = new SchedulingChangeDiffer(
            Substitute.For<ISchedulePlanExplainer>(), TimeProvider.System);
        var precheck = new SchedulingMutationPrecheck(mediator, scheduler, registry,
            Substitute.For<ICronScheduleValidator>(), changeDiffer);
        return new SchedulingAiToolFacade(
            mediator,
            scheduler,
            registry,
            Substitute.For<ISchedulePlanExplainer>(),
            precheck,
            Options.Create(new SchedulingOptions()),
            Options.Create(new DeploymentOptions()));
    }
}
