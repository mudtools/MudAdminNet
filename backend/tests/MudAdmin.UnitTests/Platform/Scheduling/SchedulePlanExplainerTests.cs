using Microsoft.Extensions.Time.Testing;

using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Platform.Scheduling.Execution;

namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>
/// 触发计划解释器（GAP-6）：未来触发时刻换算、条数收敛与非法表达式降级。
/// </summary>
public sealed class SchedulePlanExplainerTests
{
    private static readonly DateTimeOffset From = new(2026, 1, 2, 0, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Cron应给出递增的未来触发时刻()
    {
        var explainer = new SchedulePlanExplainer();

        var plan = explainer.Explain("cron", "0 0 3 * * ?", intervalSeconds: null, count: 3, fromTimeUtc: From);

        Assert.True(plan.Valid);
        Assert.Equal("cron", plan.TriggerType);
        Assert.Equal(3, plan.NextFireTimes.Count);
        Assert.All(plan.NextFireTimes, time => Assert.Equal(TimeSpan.Zero, time.Offset));
        Assert.True(plan.NextFireTimes.SequenceEqual(plan.NextFireTimes.OrderBy(time => time)));

        // 起点 00:30，下一个 03:00，之后每天 03:00
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 0, 0, TimeSpan.Zero), plan.NextFireTimes[0]);
        Assert.Equal(new DateTimeOffset(2026, 1, 3, 3, 0, 0, TimeSpan.Zero), plan.NextFireTimes[1]);
        Assert.Contains("未来 3 次触发", plan.HumanReadableNote, StringComparison.Ordinal);
    }

    [Fact]
    public void 未指定起点时应使用注入时钟()
    {
        var clock = new FakeTimeProvider(From);
        var explainer = new SchedulePlanExplainer(clock);

        var plan = explainer.Explain("interval", null, intervalSeconds: 60, count: 2, fromTimeUtc: null);

        Assert.Equal(From.AddMinutes(1), plan.NextFireTimes[0]);
        Assert.Equal(From.AddMinutes(2), plan.NextFireTimes[1]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Cron为空应返回失败(string? expression)
    {
        var plan = new SchedulePlanExplainer().Explain("cron", expression, null, 5, From);

        Assert.False(plan.Valid);
        Assert.Empty(plan.NextFireTimes);
        Assert.Contains("不能为空", plan.HumanReadableNote, StringComparison.Ordinal);
    }

    [Fact]
    public void 非法Cron应返回失败且不抛异常()
    {
        var plan = new SchedulePlanExplainer().Explain("cron", "每天三点半", null, 5, From);

        Assert.False(plan.Valid);
        Assert.Empty(plan.NextFireTimes);
        Assert.Contains("无法解析", plan.HumanReadableNote, StringComparison.Ordinal);
    }

    [Fact]
    public void 固定间隔应按秒等差展开()
    {
        var plan = new SchedulePlanExplainer().Explain("interval", null, intervalSeconds: 90, count: 3,
            fromTimeUtc: From);

        Assert.True(plan.Valid);
        Assert.Equal("interval", plan.TriggerType);
        Assert.Equal("90 秒", plan.Expression);
        Assert.Equal([From.AddSeconds(90), From.AddSeconds(180), From.AddSeconds(270)], plan.NextFireTimes);
        Assert.Contains("每 90 秒执行一次", plan.HumanReadableNote, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-1)]
    public void 非正固定间隔应返回失败(int? intervalSeconds)
    {
        var plan = new SchedulePlanExplainer().Explain("interval", null, intervalSeconds, 3, From);

        Assert.False(plan.Valid);
        Assert.Empty(plan.NextFireTimes);
        Assert.Contains("必须大于 0", plan.HumanReadableNote, StringComparison.Ordinal);
    }

    [Fact]
    public void 手动任务没有固定计划()
    {
        var plan = new SchedulePlanExplainer().Explain("manual", null, null, 5, From);

        Assert.True(plan.Valid);
        Assert.Empty(plan.NextFireTimes);
        Assert.Contains("没有固定计划", plan.HumanReadableNote, StringComparison.Ordinal);
    }

    [Fact]
    public void 未知触发类型如实标注不支持()
    {
        var plan = new SchedulePlanExplainer().Explain("calendar", null, null, 5, From);

        Assert.Contains("暂不支持的触发类型：calendar", plan.HumanReadableNote, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(-3, 10)]
    [InlineData(1, 1)]
    [InlineData(9, 9)]
    [InlineData(10, 10)]
    [InlineData(50, 10)]
    public void 预览条数应收敛到固定上限(int requested, int expected)
    {
        var plan = new SchedulePlanExplainer().Explain("interval", null, intervalSeconds: 60, count: requested,
            fromTimeUtc: From);

        Assert.Equal(expected, plan.NextFireTimes.Count);
    }

    [Fact]
    public void Cron预览同样允许到上限10次()
    {
        var plan = new SchedulePlanExplainer().Explain("cron", "0 0 3 * * ?", null, count: 12, fromTimeUtc: From);

        Assert.True(plan.Valid);
        Assert.Equal(10, plan.NextFireTimes.Count);
    }
}
