using NSubstitute;
using Quartz;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Infrastructure.Abstractions.Scheduling;
using MudAdmin.Platform.Scheduling.Management;

namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>
/// 任务视图投影（P1-2）：无触发器 / 全暂停 / ERROR / BLOCKED / COMPLETE / NORMAL 六态，
/// 以及手动触发忽略、下次触发时间取最小、重试缺省值与执行器名兜底等字段口径。
/// </summary>
public sealed class JobScheduleProjectorTests
{
    private static readonly JobKey Key = new("jobLogClean", "mudadmin");

    [Fact]
    public void 无触发器时展示为仅手动且状态为空()
    {
        var item = Project([]);

        Assert.Equal("manual", item.TriggerType);
        Assert.False(item.Scheduled);
        Assert.False(item.Paused);
        Assert.Null(item.TriggerState);
        Assert.Equal("jobLogClean", item.Name);
        Assert.Equal("mudadmin", item.Group);
    }

    [Fact]
    public void 全部触发器暂停时归并为已暂停()
    {
        var item = Project(
            [(Cron("0 0 3 * * ?"), TriggerState.Paused), (Cron("0 0 4 * * ?"), TriggerState.Paused)]);

        Assert.True(item.Paused);
        Assert.Equal("PAUSED", item.TriggerState);
        Assert.Equal("cron", item.TriggerType);
        // 展示字段沿用既有口径：多个同类触发器时后者覆盖前者
        Assert.Equal("0 0 4 * * ?", item.Cron);
    }

    [Fact]
    public void 任一错误触发器优先展示为错误()
    {
        var item = Project([(Cron("0 0 3 * * ?"), TriggerState.Normal), (Simple(30), TriggerState.Error)]);

        Assert.Equal("ERROR", item.TriggerState);
    }

    [Fact]
    public void 存在阻塞触发器时展示为阻塞()
    {
        var item = Project([(Cron("0 0 3 * * ?"), TriggerState.Blocked), (Simple(30), TriggerState.Normal)]);

        Assert.Equal("BLOCKED", item.TriggerState);
        Assert.False(item.Paused);
    }

    [Fact]
    public void 全部完成时展示为完成()
    {
        var item = Project([(Simple(30), TriggerState.Complete), (Simple(60), TriggerState.Complete)]);

        Assert.Equal("COMPLETE", item.TriggerState);
    }

    [Fact]
    public void 有正常触发器时展示为正常()
    {
        var item = Project([(Simple(30), TriggerState.Normal), (Simple(60), TriggerState.Complete)]);

        Assert.Equal("NORMAL", item.TriggerState);
        Assert.Equal("interval", item.TriggerType);
        Assert.Equal(60, item.IntervalSeconds);
    }

    [Fact]
    public void 分组整体暂停等价于逐触发器暂停()
    {
        var item = Project([], groupPaused: true);

        Assert.True(item.Paused);
        Assert.Null(item.TriggerState);
    }

    [Fact]
    public void 手动触发不计入调度计划()
    {
        var manual = Substitute.For<ITrigger>();
        manual.Key.Returns(new TriggerKey("MT_x", TriggerKey.DefaultGroup));
        manual.JobDataMap.Returns(new JobDataMap
        {
            [SchedulerConstants.ManualTrigger] = "true"
        });

        var item = Project([(manual, TriggerState.Complete)]);

        Assert.Equal("manual", item.TriggerType);
        Assert.Null(item.TriggerState);
    }

    [Fact]
    public void 多个触发器时下次触发时间取最早()
    {
        var first = Simple(30);
        first.NextFireTimeUtc.Returns(DateTimeOffset.UtcNow.AddMinutes(1));
        var second = Cron("0 0 4 * * ?");
        second.NextFireTimeUtc.Returns(DateTimeOffset.UtcNow.AddHours(2));

        var item = Project([(second, TriggerState.Normal), (first, TriggerState.Normal)]);

        Assert.NotNull(item.NextFireTimeUtc);
        Assert.True(item.NextFireTimeUtc!.Value < DateTimeOffset.UtcNow.AddHours(2));
    }

    [Fact]
    public void 数据映射缺失时执行器名回退任务键并沿用重试缺省()
    {
        var data = new JobDataMap();
        var item = Project([(Cron("0 0 3 * * ?"), TriggerState.Normal)], dataMap: data);

        Assert.Equal("jobLogClean", item.ExecutorName);
        Assert.Equal(JobRetryDefaults.MaxRetryTimes, item.MaxRetryTimes);
        Assert.Equal(JobRetryDefaults.RetryInterval, item.RetryInterval);
    }

    [Fact]
    public void 持久数据应覆盖展示名参数与重试配置()
    {
        var data = new JobDataMap
        {
            [MudAdminJob.ExecutorNameKey] = "demoExecutor",
            [MudAdminJob.DisplayNameKey] = "每日清理",
            [MudAdminJob.JobParamsKey] = "{\"days\":30}",
            [MudAdminJob.MaxRetryTimesKey] = "5",
            [MudAdminJob.RetryIntervalKey] = "9"
        };

        var item = Project([(Cron("0 0 3 * * ?"), TriggerState.Normal)], dataMap: data);

        Assert.Equal("demoExecutor", item.ExecutorName);
        Assert.Equal("每日清理", item.DisplayName);
        Assert.Equal("{\"days\":30}", item.JobParams);
        Assert.Equal(5, item.MaxRetryTimes);
        Assert.Equal(9, item.RetryInterval);
    }

    private static JobScheduleItem Project(
        IReadOnlyList<(ITrigger Trigger, TriggerState State)> triggers,
        bool groupPaused = false,
        JobDataMap? dataMap = null)
    {
        var detail = Substitute.For<IJobDetail>();
        detail.Description.Returns("描述");
        return JobScheduleProjector.Project(Key, detail.Description, dataMap ?? new JobDataMap(), triggers, groupPaused);
    }

    private static ICronTrigger Cron(string expression)
    {
        var trigger = Substitute.For<ICronTrigger>();
        trigger.Key.Returns(new TriggerKey("t-" + Guid.NewGuid().ToString("N"), "mudadmin"));
        trigger.CronExpressionString.Returns(expression);
        trigger.JobDataMap.Returns(new JobDataMap());
        return trigger;
    }

    private static ISimpleTrigger Simple(int intervalSeconds)
    {
        var trigger = Substitute.For<ISimpleTrigger>();
        trigger.Key.Returns(new TriggerKey("t-" + Guid.NewGuid().ToString("N"), "mudadmin"));
        trigger.RepeatInterval.Returns(TimeSpan.FromSeconds(intervalSeconds));
        trigger.JobDataMap.Returns(new JobDataMap());
        return trigger;
    }
}
