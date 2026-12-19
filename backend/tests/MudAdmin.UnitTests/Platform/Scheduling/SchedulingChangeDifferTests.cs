using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Platform.Scheduling.Ai;

namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>变更字段差异清单的判定口径（与 AI 预检卡片同一判据）。</summary>
public sealed class SchedulingChangeDifferTests
{
    [Fact]
    public void 新建任务返回新增任务标记()
    {
        var fields = SchedulingChangeDiffer.PlanChangedFields(Bo(), null);

        Assert.Equal(["新增任务"], fields);
    }

    [Fact]
    public void 定义完全一致时无变更字段()
    {
        var current = Vo();

        var fields = SchedulingChangeDiffer.PlanChangedFields(Bo(), current);

        Assert.Empty(fields);
    }

    [Fact]
    public void 各字段差异按固定顺序命中()
    {
        var current = Vo();
        var body = Bo("新名称", "interval", null, 60, "{\"p\":1}", 5, 9, true);

        var fields = SchedulingChangeDiffer.PlanChangedFields(body, current);

        Assert.Equal(
            ["任务名称", "触发方式", "Cron 表达式", "固定间隔", "执行参数", "最大重试次数", "重试间隔", "启用状态"],
            fields);
    }

    [Fact]
    public void 触发方式大小写差异视为未变更且空触发类型回退当前值()
    {
        var current = Vo(triggerType: "cron");

        Assert.Empty(SchedulingChangeDiffer.PlanChangedFields(Bo(triggerType: "CRON"), current));
        Assert.Empty(SchedulingChangeDiffer.PlanChangedFields(Bo(triggerType: null), current));
    }

    private static CustomJobBo Bo(string? jobName = "任务A", string? triggerType = "cron",
        string? cronExpression = "0 0 3 * * ?", int? intervalSeconds = null, string? jobParams = "{}",
        int? maxRetryTimes = 3, int? retryInterval = 5, bool paused = false)
        => new(null, jobName, "demoJob", triggerType, cronExpression, intervalSeconds, jobParams,
            maxRetryTimes, retryInterval, "说明", paused);

    private static CustomJobVo Vo(string triggerType = "cron")
        => new("1", "demoJob-mudadmin", "任务A", "demoJob", "custom", "说明", triggerType,
            "0 0 3 * * ?", null, "{}", 3, 5, false, null, null);
}
