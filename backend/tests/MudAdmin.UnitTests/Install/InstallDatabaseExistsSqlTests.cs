using MudAdmin.Install;
using MudAdmin.Seeding;

namespace MudAdmin.UnitTests.Install;

/// <summary>
/// 已安装状态校正的"库是否存在"探活 SQL 测试。
/// 该探活只在明确回答"库不存在"时才重置安装状态，故 SQL 必须是对应方言下能真正执行的形态：
/// 不得残留 <c>@</c> 参数占位符（安装期探测实例未开参数化，原因见 InstallService.SqlLiteral），
/// 库名必须按方言转义；Oracle/SQLite 不参与判定。
/// </summary>
public sealed class InstallDatabaseExistsSqlTests
{
    [Theory]
    [InlineData("mysql")]
    [InlineData("sqlserver")]
    [InlineData("postgresql")]
    [InlineData("MySQL")]
    public void 网络库探活SQL不得保留参数占位符(string provider)
    {
        var sql = InstallService.BuildDatabaseExistsSql(provider, "ry-vue-plus");

        Assert.NotNull(sql);
        Assert.DoesNotContain("@", sql);
        Assert.Contains("'ry-vue-plus'", sql);
    }

    [Theory]
    [InlineData("mysql", "information_schema.SCHEMATA")]
    [InlineData("sqlserver", "DB_ID(")]
    [InlineData("postgresql", "pg_database")]
    public void 各方言查询对应元数据视图(string provider, string expected)
    {
        var sql = InstallService.BuildDatabaseExistsSql(provider, "ry-vue-plus");

        Assert.NotNull(sql);
        Assert.Contains(expected, sql);
    }

    [Theory]
    [InlineData("oracle")]
    [InlineData("sqlite")]
    [InlineData("")]
    public void 无法判定的方言返回空(string provider)
        => Assert.Null(InstallService.BuildDatabaseExistsSql(provider, "ry-vue-plus"));

    [Fact]
    public void 库名转义单引号()
    {
        var sql = InstallService.BuildDatabaseExistsSql("mysql", "o'brien");

        Assert.NotNull(sql);
        Assert.Contains("'o''brien'", sql);
    }
}
