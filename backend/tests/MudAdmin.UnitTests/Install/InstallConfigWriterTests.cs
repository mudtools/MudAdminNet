using System.Text.Json;

using MudAdmin.Install;
using MudAdmin.Seeding;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.Install;

/// <summary>
/// 安装向导写部署配置的合并语义：只覆盖安装决定的节，运维手工键必须保留；
/// 非法 JSON 必须拒绝写入而非静默覆盖。
/// </summary>
public sealed class InstallConfigWriterTests
{
    private static Dictionary<string, object?> Overrides() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["freeSql"] = new Dictionary<string, object?>
        {
            ["provider"] = "mysql",
            ["connectionString"] = "Server=127.0.0.1;Database=ry;Uid=u;Pwd=p;"
        },
        ["redis"] = new Dictionary<string, object?>
        {
            ["configuration"] = "127.0.0.1:6379",
            ["database"] = 2
        }
    };

    [Fact]
    public void 全新部署应生成两节配置()
    {
        var merged = InstallConfigWriter.Merge(null, Overrides());

        using var document = JsonDocument.Parse(merged);
        Assert.Equal("mysql", document.RootElement.GetProperty("freeSql").GetProperty("provider").GetString());
        Assert.Equal(2, document.RootElement.GetProperty("redis").GetProperty("database").GetInt32());
    }

    [Fact]
    public void 安装前手工添加的键应保留()
    {
        const string existing = """
        {
          "redis": { "configuration": "old:6379", "database": 0, "monitorScanMaxKeys": 5000 },
          "oss": { "maxFileSize": 5242880 },
          "Custom": { "OpsNote": "值班手工添加" }
        }
        """;

        var merged = InstallConfigWriter.Merge(existing, Overrides());

        using var document = JsonDocument.Parse(merged);
        // 被覆盖：安装决定的两节
        Assert.Equal(2, document.RootElement.GetProperty("redis").GetProperty("database").GetInt32());
        // 保留：同节下的非安装键 + 其它自定节
        Assert.Equal(5000, document.RootElement.GetProperty("redis").GetProperty("monitorScanMaxKeys").GetInt32());
        Assert.Equal(5242880, document.RootElement.GetProperty("oss").GetProperty("maxFileSize").GetInt64());
        Assert.Equal("值班手工添加", document.RootElement.GetProperty("Custom").GetProperty("OpsNote").GetString());
    }

    [Fact]
    public void 节名大小写不同也应被覆盖而非重复()
    {
        const string existing = """{ "FreeSql": { "provider": "sqlite" } }""";

        var merged = InstallConfigWriter.Merge(existing, Overrides());

        using var document = JsonDocument.Parse(merged);
        var freeSqlProperties = document.RootElement.EnumerateObject()
            .Where(property => string.Equals(property.Name, "freeSql", StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.Single(freeSqlProperties);
        Assert.Equal("mysql", freeSqlProperties[0].Value.GetProperty("provider").GetString());
    }

    [Fact]
    public void 现有文件非法JSON时应拒绝写入()
    {
        var exception = Assert.Throws<ServiceException>(() =>
            InstallConfigWriter.Merge("{ not-json", Overrides()));

        Assert.Contains("不是合法 JSON", exception.Message);
    }

    [Fact]
    public void 空文件内容视为全新部署()
    {
        var merged = InstallConfigWriter.Merge("   ", Overrides());

        using var document = JsonDocument.Parse(merged);
        Assert.True(document.RootElement.TryGetProperty("freeSql", out _));
    }

    [Fact]
    public void 向导缓存连接串不应包含库号()
    {
        var connection = InstallService.BuildRedisConfiguration(
            new InstallService.RedisSpec("127.0.0.1", 6379, "p@ss", 3));

        // 库号只经 Redis:Database 表达，连接串里再写一份会让两个来源漂移
        Assert.DoesNotContain("defaultDatabase", connection, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("abortConnect=false", connection, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("p,a")]
    [InlineData("p\"a")]
    [InlineData(" p")]
    public void 缓存密码无法无损写入连接串时应拒绝(string password)
        => Assert.Throws<ServiceException>(() => InstallService.BuildRedisConfiguration(
            new InstallService.RedisSpec("127.0.0.1", 6379, password, 3)));
}
