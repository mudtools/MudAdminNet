using MudAdmin.Install;

namespace MudAdmin.UnitTests.Install;

/// <summary>安装期连接串构造测试：探活连接超时须可覆写，避免被外层探活预算中途取消。</summary>
public sealed class InstallConnectionStringTests
{
    [Theory]
    [InlineData("postgresql", "Timeout=10;")]
    [InlineData("mysql", "Connection Timeout=10;")]
    [InlineData("sqlserver", "Connection Timeout=10;")]
    [InlineData("oracle", "Connection Timeout=10;")]
    public void 默认连接超时为十秒(string provider, string expected)
    {
        var connectionString = InstallConnectionString.BuildDatabaseConnectionString(
            new DbSpec(provider, "127.0.0.1", 5432, "mud", "user", "pwd", false), includeDatabase: true);

        Assert.Contains(expected, connectionString);
    }

    [Theory]
    [InlineData("postgresql", "Timeout=4;")]
    [InlineData("mysql", "Connection Timeout=4;")]
    [InlineData("sqlserver", "Connection Timeout=4;")]
    [InlineData("oracle", "Connection Timeout=4;")]
    public void 探活可覆写连接超时(string provider, string expected)
    {
        var connectionString = InstallConnectionString.BuildDatabaseConnectionString(
            new DbSpec(provider, "127.0.0.1", 5432, "mud", "user", "pwd", false),
            includeDatabase: false, connectTimeoutSeconds: 4);

        Assert.Contains(expected, connectionString);
        Assert.DoesNotContain("Timeout=10", connectionString);
    }
}
