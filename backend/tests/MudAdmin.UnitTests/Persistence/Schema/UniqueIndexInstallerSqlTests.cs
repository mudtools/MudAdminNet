using FreeSql;

using MudAdmin.Install;
using MudAdmin.Seeding;

namespace MudAdmin.UnitTests.Persistence.Schema;

/// <summary>
/// 唯一索引存在性探测 SQL 的方言生成测试。
/// 回归：SQL 若保留 <c>@table</c>/<c>@name</c> 占位符，在 <c>UseNoneCommandParameter(true)</c> 下
/// FreeSql 不会为原始 Ado.Sql 登记 DbParameter，MySQL 驱动抛 "Parameter '@table' must be defined"，
/// 导致启动期 4 个业务唯一索引全部安装失败。
/// </summary>
public sealed class UniqueIndexInstallerSqlTests
{
    [Theory]
    [InlineData(DataType.MySql)]
    [InlineData(DataType.PostgreSQL)]
    [InlineData(DataType.SqlServer)]
    [InlineData(DataType.Oracle)]
    public void 索引探测SQL不得保留参数占位符(DataType dataType)
    {
        var sql = UniqueIndexInstaller.BuildExistsSql(dataType, "sys_user", "uk_sys_user_user_name_del_flag");

        Assert.NotNull(sql);
        Assert.DoesNotContain("@", sql);
        Assert.Contains("'sys_user'", sql);
        Assert.Contains("'uk_sys_user_user_name_del_flag'", sql);
    }

    [Fact]
    public void 未识别方言返回空以便调用方直接尝试创建()
        => Assert.Null(UniqueIndexInstaller.BuildExistsSql(DataType.Sqlite, "sys_user", "uk_sys_user_user_name_del_flag"));

    [Fact]
    public void 字面量转义单引号()
    {
        var sql = UniqueIndexInstaller.BuildExistsSql(DataType.MySql, "o'brien", "uk'x");

        Assert.NotNull(sql);
        Assert.Contains("'o''brien'", sql);
        Assert.Contains("'uk''x'", sql);
    }
}
