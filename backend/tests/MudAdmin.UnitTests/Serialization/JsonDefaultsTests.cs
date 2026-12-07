using System.Text.Json;

using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.UnitTests.Serialization;

/// <summary>
/// JsonDefaults 三档配置的契约测试（docs/PRD/PRD-14-JSON序列化统一治理与缺陷修复-v1.0.md §6）：
/// Web = 对前端/进程间传输（省略空值）；Storage = 落库往返（保留空值）；LocalFile = 本地文件（缩进 + 中文不转义）。
/// </summary>
public sealed class JsonDefaultsTests
{
    private sealed record IdHolder(long Id);

    private sealed record NullableHolder(string? Name, int Count);

    [Fact]
    public void Web档可从字符串读取雪花ID()
    {
        var value = JsonSerializer.Deserialize<IdHolder>(
            "{\"id\":\"1761400000000012345\"}", JsonDefaults.Web);

        Assert.Equal(1761400000000012345L, value!.Id);
    }

    [Fact]
    public void Web档省略空值且保持驼峰()
    {
        var json = JsonSerializer.Serialize(new NullableHolder(null, 3), JsonDefaults.Web);

        Assert.Equal("{\"count\":3}", json);
    }

    [Fact]
    public void Storage档保留空值以保证落库往返()
    {
        var json = JsonSerializer.Serialize(new NullableHolder(null, 3), JsonDefaults.Storage);

        Assert.Equal("{\"name\":null,\"count\":3}", json);
    }

    [Fact]
    public void LocalFile档缩进且中文不转义()
    {
        var json = JsonSerializer.Serialize(new NullableHolder("中文", 1), JsonDefaults.LocalFile);

        Assert.Contains("\n", json, StringComparison.Ordinal);
        Assert.Contains("中文", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void 工厂可在基础档上追加开关()
    {
        var options = JsonDefaults.CreateWeb(o => o.WriteIndented = true);
        var json = JsonSerializer.Serialize(new NullableHolder(null, 1), options);

        Assert.Contains("\n", json, StringComparison.Ordinal);
        Assert.Null(options.DictionaryKeyPolicy);
    }
}
