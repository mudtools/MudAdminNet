using MudAdmin.Platform.Scheduling.Management;

namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>多触发器状态归并为单一展示态的判定口径。</summary>
public sealed class QuartzJobSchedulerTriggerStateTests
{
    [Fact]
    public void 无触发器返回空且优先级为错误暂停阻塞完成正常()
    {
        Assert.Null(QuartzJobScheduler.ResolveTriggerState(0, 0, false));
        Assert.Equal("ERROR", QuartzJobScheduler.ResolveTriggerState(2, 2, true, blockedCount: 1, completeCount: 1));
        Assert.Equal("PAUSED", QuartzJobScheduler.ResolveTriggerState(2, 2, false));
        Assert.Equal("BLOCKED", QuartzJobScheduler.ResolveTriggerState(2, 0, false, blockedCount: 1));
        Assert.Equal("COMPLETE", QuartzJobScheduler.ResolveTriggerState(2, 0, false, completeCount: 2));
        Assert.Equal("NORMAL", QuartzJobScheduler.ResolveTriggerState(2, 1, false, completeCount: 1));
    }
}
