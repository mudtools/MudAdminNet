using Mediator;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.SharedKernel.Constants;
using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.Monitor;
using MudAdmin.Domain.System;
using MudAdmin.Platform.Scheduling.Ai;
using MudAdmin.SharedKernel.Domain;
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

    /// <summary>
    /// 日志查询参数对象（NA-4）：分页兜底、页大小上限与筛选槽位（含 group=null）必须与契约一致，
    /// 避免多参拼装时把执行器名/分组错位。
    /// </summary>
    [Fact]
    public async Task 日志查询应兜底分页并收敛页大小()
    {
        var mediator = Substitute.For<IMediator>();
#pragma warning disable CA2012
        mediator.Send(Arg.Any<GetSysJobLogPageQuery>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult(PageResult.Build<SysJobLogVo>()));
#pragma warning restore CA2012
        var facade = CreateFacade(mediator, Substitute.For<IJobScheduler>(), Substitute.For<IJobExecutorRegistry>());

        await facade.GetJobLogsAsync("任务A", "jobLogClean", null, null, null, null, null, 0, 999, CancellationToken.None);

#pragma warning disable CA2012
        await mediator.Received(1).Send(
            Arg.Is<GetSysJobLogPageQuery>(query =>
                query.Page.PageNum == PageQuery.DefaultPageNum
                && query.Page.PageSize == 20
                && query.JobName == "任务A"
                && query.ExecutorName == "jobLogClean"
                && query.JobGroup == null),
            Arg.Any<CancellationToken>());
#pragma warning restore CA2012
    }

    [Fact]
    public async Task misfire查询应携带分组并固定日志类型与页大小()
    {
        var mediator = Substitute.For<IMediator>();
#pragma warning disable CA2012
        mediator.Send(Arg.Any<GetSysJobLogPageQuery>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult(PageResult.Build<SysJobLogVo>()));
#pragma warning restore CA2012
        var facade = CreateFacade(mediator, Substitute.For<IJobScheduler>(), Substitute.For<IJobExecutorRegistry>());

        await facade.GetMisfireRecordsAsync("任务A", "mudadmin", null, null, 999, CancellationToken.None);

#pragma warning disable CA2012
        await mediator.Received(1).Send(
            Arg.Is<GetSysJobLogPageQuery>(query =>
                query.JobGroup == "mudadmin"
                && query.LogType == JobLogTypes.Misfire
                && query.Status == "1"
                && query.Page.PageSize == 50),
            Arg.Any<CancellationToken>());
#pragma warning restore CA2012
    }

    [Fact]
    public async Task 任务列表应按注册态与关键字筛选()
    {
        var mediator = Substitute.For<IMediator>();
#pragma warning disable CA2012
        mediator.Send(Arg.Any<GetCustomJobListQuery>(), Arg.Any<CancellationToken>())
            .Returns(ValueTask.FromResult<IReadOnlyList<CustomJobVo>>([]));
#pragma warning restore CA2012
        var scheduler = Substitute.For<IJobScheduler>();
        scheduler.Manageable.Returns(true);
        scheduler.GetJobsAsync(Arg.Any<CancellationToken>()).Returns(
        [
            new JobScheduleItem(Name: "alpha", Group: "mudadmin", ExecutorName: "alpha", Description: "已注册",
                TriggerType: "manual", Cron: null, IntervalSeconds: null, NextFireTimeUtc: null,
                Paused: false, TriggerState: "Normal"),
            new JobScheduleItem(Name: "beta", Group: "mudadmin", ExecutorName: "beta", Description: "未注册",
                TriggerType: "manual", Cron: null, IntervalSeconds: null, NextFireTimeUtc: null,
                Paused: false, TriggerState: "Normal")
        ]);
        var registry = Substitute.For<IJobExecutorRegistry>();
        registry.All.Returns(new Dictionary<string, JobExecutorDescriptor>(StringComparer.OrdinalIgnoreCase)
        {
            ["alpha"] = new JobExecutorDescriptor("alpha", typeof(object), "mudadmin", "已注册")
        });
        var facade = CreateFacade(mediator, scheduler, registry);

        var registeredOnly = await facade.GetJobListAsync(null, null, null, null, false, CancellationToken.None);
        Assert.Equal(["alpha"], registeredOnly.Select(static job => job.Name));

        var byKeyword = await facade.GetJobListAsync("beta", null, null, null, true, CancellationToken.None);
        Assert.Equal(["beta"], byKeyword.Select(static job => job.Name));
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
