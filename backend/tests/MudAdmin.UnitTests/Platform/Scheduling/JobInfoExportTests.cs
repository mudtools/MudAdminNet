using MudAdmin.Api.Contracts.Dtos.Monitor;

namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>调度导出投影：状态必须区分“仅手动 / 已暂停 / 运行中”，计划与重试字段与列表一致。</summary>
public sealed class JobInfoExportTests
{
    [Fact]
    public void 仅手动任务导出状态应为仅手动()
    {
        var row = JobInfoExportVo.From(Job(
            triggerType: "manual", scheduled: false, paused: false, cron: null, intervalSeconds: null));

        Assert.Equal("仅手动", row.TriggerType);
        Assert.Equal("-", row.Plan);
        Assert.Equal("仅手动", row.Status);
    }

    [Fact]
    public void 暂停任务导出状态应为已暂停且保留Cron计划()
    {
        var row = JobInfoExportVo.From(Job(
            triggerType: "cron", scheduled: true, paused: true, cron: "0 0 * * * ?"));

        Assert.Equal("Cron", row.TriggerType);
        Assert.Equal("0 0 * * * ?", row.Plan);
        Assert.Equal("已暂停", row.Status);
    }

    [Fact]
    public void 运行中的间隔任务应导出间隔计划与重试策略()
    {
        var next = new DateTimeOffset(2026, 11, 22, 10, 30, 0, TimeSpan.Zero);
        var row = JobInfoExportVo.From(Job(
            triggerType: "interval", scheduled: true, paused: false, intervalSeconds: 30, nextFireTime: next));

        Assert.Equal("固定间隔", row.TriggerType);
        Assert.Equal("每 30s", row.Plan);
        Assert.Equal(next.UtcDateTime, row.NextFireTime!.Value);
        Assert.Equal("运行中", row.Status);
        Assert.Equal("3 次 / 5s", row.Retry);
        Assert.Equal("是", row.Manageable);
    }

    private static JobInfoVo Job(
        string triggerType,
        bool scheduled,
        bool paused,
        string? cron = null,
        int? intervalSeconds = null,
        DateTimeOffset? nextFireTime = null)
        => new(
            "demoJob",
            "mudadmin",
            "demoJob",
            "演示任务",
            3,
            5,
            scheduled,
            triggerType,
            cron,
            intervalSeconds,
            nextFireTime,
            paused,
            Manageable: true);
}
