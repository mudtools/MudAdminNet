using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>
/// 事件触发时间计算（flow_event_wait.trigger_type / trigger_interval）：
/// AFTER 相对时长、FIXED 重复间隔、POINT_IN_TIME 绝对时间点。
/// </summary>
public class WorkflowEventTriggerTests
{
    private static readonly DateTime Baseline = new(2026, 11, 18, 9, 0, 0, DateTimeKind.Unspecified);

    [Theory]
    [InlineData("PT5M", 5)]
    [InlineData("PT1H30M", 90)]
    [InlineData("P1D", 1440)]
    [InlineData("P1DT2H", 1560)]
    [InlineData("600", 10)]
    public void 相对时长_应可解析(string interval, int expectedMinutes)
        => Assert.Equal(expectedMinutes, (int)WorkflowEventTriggers.ParseDuration(interval).TotalMinutes);

    [Fact]
    public void 相对时长非法应拒绝()
        => Assert.Throws<DomainException>(() => WorkflowEventTriggers.ParseDuration("5分钟"));

    [Fact]
    public void 相对时长必须大于零()
        => Assert.Throws<DomainException>(() => WorkflowEventTriggers.ParseDuration("PT0S"));

    [Fact]
    public void AFTER_应按基线时间顺延()
        => Assert.Equal(Baseline.AddMinutes(5),
            WorkflowEventTriggers.ComputeNextTrigger(WorkflowEventTriggerType.After, "PT5M", Baseline));

    [Fact]
    public void POINT_IN_TIME_应解析绝对时间()
        => Assert.Equal(new DateTime(2026, 12, 1, 10, 30, 0),
            WorkflowEventTriggers.ComputeNextTrigger(WorkflowEventTriggerType.PointInTime,
                "2026-12-01 10:30:00", Baseline));

    [Fact]
    public void POINT_IN_TIME_应按指定时区换算为UTC()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Shanghai");

        Assert.Equal(new DateTime(2026, 12, 1, 2, 30, 0, DateTimeKind.Utc),
            WorkflowEventTriggers.ComputeNextTrigger(WorkflowEventTriggerType.PointInTime,
                "2026-12-01 10:30:00", Baseline, null, zone));
    }

    [Fact]
    public void POINT_IN_TIME_应正确处理夏令时与冬令时()
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

        // 夏令时 EDT（UTC-4）：2026-07-15 10:30 → 14:30Z
        Assert.Equal(new DateTime(2026, 7, 15, 14, 30, 0, DateTimeKind.Utc),
            WorkflowEventTriggers.ParsePointInTime("2026-07-15 10:30:00", zone));
        // 冬令时 EST（UTC-5）：2026-01-15 10:30 → 15:30Z
        Assert.Equal(new DateTime(2026, 1, 15, 15, 30, 0, DateTimeKind.Utc),
            WorkflowEventTriggers.ParsePointInTime("2026-01-15 10:30:00", zone));
    }

    [Fact]
    public void FIXED_应解析重复次数与间隔()
    {
        Assert.Equal(Baseline.AddMinutes(10),
            WorkflowEventTriggers.ComputeNextTrigger(WorkflowEventTriggerType.Fixed, "R3/PT10M", Baseline));
        Assert.Equal(3, WorkflowEventTriggers.ParseFixedRepeatCount("R3/PT10M", null));
        Assert.Equal(5, WorkflowEventTriggers.ParseFixedRepeatCount("PT10M", 5));
    }

    [Fact]
    public void FIXED_达到最大次数后不再触发()
    {
        Assert.Null(WorkflowEventTriggers.ComputeFollowingTrigger(WorkflowEventTriggerType.Fixed, "R2/PT10M",
            Baseline, 2, 2));
        Assert.Equal(Baseline.AddMinutes(10),
            WorkflowEventTriggers.ComputeFollowingTrigger(WorkflowEventTriggerType.Fixed, "R2/PT10M", Baseline, 1, 2));
    }

    [Fact]
    public void 非固定间隔策略不重复触发()
        => Assert.Null(WorkflowEventTriggers.ComputeFollowingTrigger(WorkflowEventTriggerType.After, "PT5M",
            Baseline, 1, null));

    [Fact]
    public void 未知触发策略应拒绝()
        => Assert.Throws<DomainException>(() =>
            WorkflowEventTriggers.ComputeNextTrigger("CRON", "* * * * *", Baseline));
}

/// <summary>节点事件配置（node.event_type + node.ext 中的触发参数）</summary>
public class WorkflowNodeEventConfigTests
{
    [Fact]
    public void 普通节点不解析事件配置()
        => Assert.Null(WorkflowNodeEventConfig.Parse(new FlowNode { NodeCode = "apply", NodeType = 1 }));

    [Fact]
    public void 定时捕获节点应解析ext参数并计算首次触发()
    {
        var node = new FlowNode
        {
            NodeCode = "timer",
            NodeType = WorkflowNodeType.Between,
            EventType = WorkflowEventType.TimerCatch,
            Ext = "[{\"code\":\"eventTriggerType\",\"value\":\"AFTER\"},{\"code\":\"eventTriggerInterval\",\"value\":\"PT30M\"},{\"code\":\"eventMaxRepeat\",\"value\":\"3\"},{\"code\":\"eventTimezone\",\"value\":\"Asia/Shanghai\"}]"
        };

        var config = WorkflowNodeEventConfig.Parse(node);
        Assert.NotNull(config);
        Assert.True(config!.IsCatchEvent);
        Assert.Equal("PT30M", config.TriggerInterval);
        Assert.Equal(3, config.MaxRepeat);

        var baseline = new DateTime(2026, 11, 18, 9, 0, 0);
        var wait = config.ToWait(1, 2, "timer", 33, baseline);
        Assert.Equal(WorkflowEventWaitStatus.Waiting, wait.Status);
        Assert.Equal(baseline.AddMinutes(30), wait.NextTriggerAt);
        Assert.Equal(33, wait.AttachedTaskId);
    }

    [Fact]
    public void 未配置节点时区应回退宿主调度时区()
    {
        var node = new FlowNode
        {
            NodeCode = "timer",
            NodeType = WorkflowNodeType.Between,
            EventType = WorkflowEventType.TimerCatch,
            Ext = "[{\"code\":\"eventTriggerType\",\"value\":\"POINT_IN_TIME\"},{\"code\":\"eventTriggerInterval\",\"value\":\"2026-12-01 10:30:00\"}]"
        };

        var zone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Shanghai");
        var wait = WorkflowNodeEventConfig.Parse(node)!
            .ToWait(1, 2, "timer", 33, new DateTime(2026, 11, 18, 9, 0, 0), defaultZone: zone);

        Assert.Equal(new DateTime(2026, 12, 1, 2, 30, 0, DateTimeKind.Utc), wait.NextTriggerAt);
    }

    [Fact]
    public void 消息捕获节点不需要触发时间()
    {
        var node = new FlowNode
        {
            NodeCode = "msg",
            NodeType = WorkflowNodeType.Between,
            EventType = WorkflowEventType.MessageCatch,
            EventName = "leave.approved"
        };

        var wait = WorkflowNodeEventConfig.Parse(node)!.ToWait(1, 2, "msg", 44, DateTime.UtcNow);

        Assert.Null(wait.NextTriggerAt);
        Assert.Equal("leave.approved", wait.EventName);
    }

    [Fact]
    public void ext非法json不阻断解析()
    {
        var node = new FlowNode
        {
            NodeCode = "timer",
            EventType = WorkflowEventType.TimerCatch,
            Ext = "not-json"
        };

        var config = WorkflowNodeEventConfig.Parse(node);
        Assert.NotNull(config);
        Assert.Null(config!.TriggerInterval);
    }
}
