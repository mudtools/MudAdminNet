using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.UnitTests.SharedKernel.Utils;

/// <summary>
/// 时段问候边界（对应源 DateUtils.getTodayHour）：
/// 0–6 凌晨 / 7–11 上午 / 12 中午 / 13–18 下午 / 19–23 晚上，边界逐值对齐源端。
/// </summary>
public class GreetingUtilsTests
{
    [Theory]
    [InlineData(0, "凌晨")]
    [InlineData(6, "凌晨")]
    [InlineData(7, "上午")]
    [InlineData(11, "上午")]
    [InlineData(12, "中午")]
    [InlineData(13, "下午")]
    [InlineData(18, "下午")]
    [InlineData(19, "晚上")]
    [InlineData(23, "晚上")]
    public void 时段边界应与源端一致(int hour, string expected)
    {
        var local = new DateTimeOffset(2026, 1, 2, hour, 0, 0, TimeSpan.FromHours(8));

        Assert.Equal(expected, GreetingUtils.DayPeriod(local));
    }

    [Fact]
    public void UTC时刻应按展示时区换算后再取时段()
    {
        // UTC 15:00 → 东八区 23:00 → 晚上（若直接按 UTC 取时段会错成"下午"）
        var utc = new DateTimeOffset(2026, 1, 2, 15, 0, 0, TimeSpan.Zero);
        var local = TimeZoneInfo.ConvertTime(utc, new DisplayOptions().Resolve());

        Assert.Equal(23, local.Hour);
        Assert.Equal("晚上", GreetingUtils.DayPeriod(local));
    }

    [Fact]
    public void 非法时区标识应回退UTC()
        => Assert.Equal(TimeZoneInfo.Utc, new DisplayOptions { TimeZone = "Not/AZone" }.Resolve());
}
