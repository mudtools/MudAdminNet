using System.Text.Json;
using MudAdmin.Api.Serialization.Json;

namespace MudAdmin.IntegrationTests.Web;

/// <summary>
/// JSON 管线回归：可空大数/日期必须使用对应可空性的转换器实现，
/// 否则 STJ 运行期抛「converter handles Int64 but asked to convert Nullable&lt;Int64&gt;」，
/// 表现为任何含可空 long 的响应/OpenAPI 文档生成失败。
/// </summary>
[Trait("Category", "Component")]
public class JsonPipelineTests
{
    private sealed class SampleDto
    {
        public long Id { get; set; }
        public long? OptionalId { get; set; }
        public ulong? OptionalULong { get; set; }
        public DateTime CreateTime { get; set; }
        public DateTime? UpdateTime { get; set; }
        public DateTimeOffset? OffsetTime { get; set; }
    }

    [Fact]
    public void 可空大数应序列化为字符串()
    {
        var options = MudAdminJsonOptions.Create();
        var json = JsonSerializer.Serialize(new SampleDto { Id = 1, OptionalId = 2 }, options);

        Assert.Contains("\"id\":\"1\"", json);
        Assert.Contains("\"optionalId\":\"2\"", json);
    }

    [Fact]
    public void 可空日期应按ISO契约输出并忽略null()
    {
        var options = MudAdminJsonOptions.Create();
        var json = JsonSerializer.Serialize(new SampleDto
        {
            CreateTime = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
            UpdateTime = null
        }, options);

        Assert.Contains("\"createTime\":\"2026-01-02T03:04:05.000Z\"", json);
        Assert.DoesNotContain("updateTime", json);
    }

    [Fact]
    public void 浮空日期不应带时区后缀()
    {
        var options = MudAdminJsonOptions.Create();
        var json = JsonSerializer.Serialize(new SampleDto
        {
            CreateTime = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Unspecified)
        }, options);

        Assert.Contains("\"createTime\":\"2026-01-02T03:04:05.000\"", json);
    }

    [Fact]
    public void 大数字符串入参应可反序列化()
    {
        var options = MudAdminJsonOptions.Create();
        var dto = JsonSerializer.Deserialize<SampleDto>(
            """{"id":"1234567890123456789","optionalId":"42"}""", options);

        Assert.NotNull(dto);
        Assert.Equal(1234567890123456789L, dto!.Id);
        Assert.Equal(42L, dto.OptionalId);
    }
}
