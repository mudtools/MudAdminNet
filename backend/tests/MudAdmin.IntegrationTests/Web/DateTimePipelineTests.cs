using System.Text.Json;

using MudAdmin.SharedKernel.Utils;
using MudAdmin.Api.Serialization.Json;

namespace MudAdmin.IntegrationTests.Web;

/// <summary>
/// 日期时区契约回归（离线，不依赖数据库）：
/// 入站带偏移归一 UTC、无偏移保持浮空；出站时刻带 Z、浮空无后缀、DateTimeOffset 保留偏移；
/// 查询区间为半开区间，纯日期上界自动扩到次日。
/// </summary>
[Trait("Category", "Component")]
public class DateTimePipelineTests
{
    private sealed class SampleDto
    {
        public DateTime Time { get; set; }
        public DateTime? OptionalTime { get; set; }
        public DateTimeOffset OffsetTime { get; set; }
    }

    [Fact]
    public void 带UTC后缀入站应归一为Utc()
    {
        var dto = JsonSerializer.Deserialize<SampleDto>(
            """{"time":"2026-11-19T02:00:00.000Z","offsetTime":"2026-11-19T02:00:00.000Z"}""",
            MudAdminJsonOptions.Create());

        Assert.NotNull(dto);
        Assert.Equal(DateTimeKind.Utc, dto!.Time.Kind);
        Assert.Equal(new DateTime(2026, 11, 19, 2, 0, 0, DateTimeKind.Utc), dto.Time);
        Assert.Equal(TimeSpan.Zero, dto.OffsetTime.Offset);
    }

    [Fact]
    public void 带偏移入站应换算为UTC()
    {
        var dto = JsonSerializer.Deserialize<SampleDto>(
            """{"time":"2026-11-19T10:00:00+08:00","offsetTime":"2026-11-19T10:00:00+08:00"}""",
            MudAdminJsonOptions.Create());

        Assert.NotNull(dto);
        Assert.Equal(new DateTime(2026, 11, 19, 2, 0, 0, DateTimeKind.Utc), dto!.Time);
        Assert.Equal(DateTimeKind.Utc, dto.Time.Kind);
    }

    [Fact]
    public void 无偏移入站应保持浮空()
    {
        var dto = JsonSerializer.Deserialize<SampleDto>(
            """{"time":"2026-11-19T10:00:00","offsetTime":"2026-11-19T10:00:00"}""",
            MudAdminJsonOptions.Create());

        Assert.NotNull(dto);
        Assert.Equal(DateTimeKind.Unspecified, dto!.Time.Kind);
        Assert.Equal(new DateTime(2026, 11, 19, 10, 0, 0), dto.Time);
    }

    [Fact]
    public void 数字时间戳入站应按Unix毫秒转UTC()
    {
        var epochMs = new DateTimeOffset(2026, 11, 19, 2, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var dto = JsonSerializer.Deserialize<SampleDto>(
            $$"""{"time":{{epochMs}},"offsetTime":{{epochMs}}}""",
            MudAdminJsonOptions.Create());

        Assert.NotNull(dto);
        Assert.Equal(new DateTime(2026, 11, 19, 2, 0, 0, DateTimeKind.Utc), dto!.Time);
        Assert.Equal(epochMs, dto.OffsetTime.ToUnixTimeMilliseconds());
    }

    [Fact]
    public void 出站应为ISO且保留偏移()
    {
        var options = MudAdminJsonOptions.Create();
        var json = JsonSerializer.Serialize(new SampleDto
        {
            Time = new DateTime(2026, 11, 19, 2, 0, 0, DateTimeKind.Utc),
            OptionalTime = new DateTime(2026, 11, 19, 0, 0, 0, DateTimeKind.Unspecified),
            OffsetTime = new DateTimeOffset(2026, 11, 19, 10, 0, 0, TimeSpan.FromHours(8))
        }, options);

        Assert.Contains("\"time\":\"2026-11-19T02:00:00.000Z\"", json);
        Assert.Contains("\"optionalTime\":\"2026-11-19T00:00:00.000\"", json);
        // STJ 默认编码器会把偏移中的 + 转义为 \u002B；JSON 解析后仍是 +08:00
        Assert.Contains("\"offsetTime\":\"2026-11-19T10:00:00.000\\u002B08:00\"", json);
    }

    [Fact]
    public void 查询区间应为半开且纯日期上界扩到次日()
    {
        var range = QueryDateRange.Parse("2026-11-19", "2026-11-19");

        Assert.Equal(new DateTime(2026, 11, 19, 0, 0, 0, DateTimeKind.Utc), range.BeginUtc);
        Assert.Equal(new DateTime(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc), range.EndExclusiveUtc);
    }

    [Fact]
    public void 查询区间应识别偏移并归一UTC()
    {
        var range = QueryDateRange.Parse("2026-11-19T00:00:00+08:00", "2026-11-19T23:59:59+08:00");

        Assert.Equal(new DateTime(2026, 11, 18, 16, 0, 0, DateTimeKind.Utc), range.BeginUtc);
        Assert.Equal(new DateTime(2026, 11, 19, 15, 59, 59, DateTimeKind.Utc), range.EndExclusiveUtc);
    }

    [Fact]
    public void 查询区间空值应返回null()
    {
        var range = QueryDateRange.Parse(null, "  ");

        Assert.Null(range.BeginUtc);
        Assert.Null(range.EndExclusiveUtc);
    }
}
