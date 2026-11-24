using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>定时触发器 cron 计算/时区解析（保存期校验与运行期推进共用）。</summary>
public sealed class WorkflowTriggerScheduleTests
{
    [Fact]
    public void 每五分钟_应算出下一个五分钟整点()
    {
        var next = WorkflowTriggerSchedule.ComputeNextFire("0 0/5 * * * ?", "UTC",
            new DateTime(2026, 1, 1, 0, 0, 30, DateTimeKind.Utc));
        Assert.Equal(new DateTime(2026, 1, 1, 0, 5, 0, DateTimeKind.Utc), next);
    }

    [Fact]
    public void 时区应参与计算()
    {
        // 上海时间每天 09:00 = UTC 01:00
        var next = WorkflowTriggerSchedule.ComputeNextFire("0 0 9 * * ?", "Asia/Shanghai",
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal(new DateTime(2026, 1, 1, 1, 0, 0, DateTimeKind.Utc), next);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void 缺少表达式应拒绝(string? cron)
        => Assert.Throws<DomainException>(() => WorkflowTriggerSchedule.ComputeNextFire(cron, null, DateTime.UtcNow));

    [Fact]
    public void 非法表达式应拒绝()
    {
        var ex = Assert.Throws<DomainException>(() =>
            WorkflowTriggerSchedule.ComputeNextFire("not a cron", null, DateTime.UtcNow));
        Assert.Contains("cron 表达式不合法", ex.Message);
    }

    [Fact]
    public void 未知时区回落UTC并可判定非法()
    {
        Assert.Equal(TimeZoneInfo.Utc, WorkflowTriggerSchedule.ResolveTimeZone("Nowhere/Zone"));
        Assert.True(WorkflowTriggerSchedule.IsValidTimeZone(null));
        Assert.True(WorkflowTriggerSchedule.IsValidTimeZone("Asia/Shanghai"));
        Assert.False(WorkflowTriggerSchedule.IsValidTimeZone("Nowhere/Zone"));
    }
}
