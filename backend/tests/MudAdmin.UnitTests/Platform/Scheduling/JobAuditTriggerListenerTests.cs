using NSubstitute;
using Quartz;

using MudAdmin.Platform.Scheduling.Execution;

namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>
/// misfire 结构化原因判定（GAP-3）：调度器未运行优先于执行中判定，未知分类兜底。
/// </summary>
public sealed class JobAuditTriggerListenerTests
{
    [Fact]
    public async Task 调度器standby时原因码为scheduler_not_running()
    {
        var scheduler = Substitute.For<IScheduler>();
        scheduler.Status.Returns(SchedulerStatus.Standby);
        var trigger = Trigger("jobLogClean", "mudadmin");

        var code = await JobAuditTriggerListener.ResolveReasonCodeAsync(
            trigger, scheduler, CancellationToken.None);

        Assert.Equal(JobMisfireReasons.SchedulerNotRunning, code);
        await scheduler.DidNotReceive().QueryFireInstances(
            Arg.Any<FireInstanceQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 调度器关闭中同样归入scheduler_not_running()
    {
        var scheduler = Substitute.For<IScheduler>();
        scheduler.Status.Returns(SchedulerStatus.Shutdown);

        var code = await JobAuditTriggerListener.ResolveReasonCodeAsync(
            Trigger("jobDataSync", "mudadmin"), scheduler, CancellationToken.None);

        Assert.Equal(JobMisfireReasons.SchedulerNotRunning, code);
    }

    [Fact]
    public async Task 同一任务仍在执行时原因码为job_in_execution()
    {
        var scheduler = Substitute.For<IScheduler>();
        scheduler.Status.Returns(SchedulerStatus.Running);
        var firing = new FireInstance("node-1", new TriggerKey("jobLogClean", "mudadmin"),
            new JobKey("jobLogClean", "mudadmin"), "fire-1", FireInstanceState.Executing,
            DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(-2), null);
        scheduler.QueryFireInstances(Arg.Any<FireInstanceQuery>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<FireInstance>(new List<FireInstance> { firing }, false, 1));

        var code = await JobAuditTriggerListener.ResolveReasonCodeAsync(
            Trigger("jobLogClean", "mudadmin"), scheduler, CancellationToken.None);

        Assert.Equal(JobMisfireReasons.JobInExecution, code);
        // 查询必须按「本任务 + 执行中」过滤，不能把其他任务的运行态误判为阻塞
        await scheduler.Received(1).QueryFireInstances(
            Arg.Is<FireInstanceQuery>(query => query.Job == new JobKey("jobLogClean", "mudadmin")
                && query.State == FireInstanceState.Executing),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 无已知信号时原因码为unknown()
    {
        var scheduler = Substitute.For<IScheduler>();
        scheduler.Status.Returns(SchedulerStatus.Running);
        scheduler.QueryFireInstances(Arg.Any<FireInstanceQuery>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<FireInstance>([], false, 0));

        var code = await JobAuditTriggerListener.ResolveReasonCodeAsync(
            Trigger("jobDataSync", "mudadmin"), scheduler, CancellationToken.None);

        Assert.Equal(JobMisfireReasons.Unknown, code);
    }

    [Theory]
    [InlineData(JobMisfireReasons.SchedulerNotRunning, "standby")]
    [InlineData(JobMisfireReasons.JobInExecution, "线程池阻塞")]
    [InlineData(JobMisfireReasons.Unknown, "原因未明")]
    public void 原因码说明覆盖全部已登记分类(string code, string expected)
    {
        Assert.Contains(expected, JobAuditTriggerListener.DescribeReason(code));
    }

    private static ITrigger Trigger(string name, string group)
    {
        var trigger = Substitute.For<ITrigger>();
        trigger.JobKey.Returns(new JobKey(name, group));
        return trigger;
    }
}
