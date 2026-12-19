using FreeSql;

using MudAdmin.Platform.Scheduling.Persistence;

namespace MudAdmin.UnitTests.Platform.Scheduling;

/// <summary>
/// 调度持久化方言单一来源（P1-5）：配置拼写归一、FreeSql 类型映射、MySQL/SQLite 特例判定共用同一入口。
/// </summary>
public sealed class SchedulingDialectsTests
{
    [Theory]
    [InlineData("mysql", "mysql")]
    [InlineData("MySQL", "mysql")]
    [InlineData("MYSQL", "mysql")]
    [InlineData("mssql", "sqlserver")]
    [InlineData("sqlserver", "sqlserver")]
    [InlineData("SQLServer", "sqlserver")]
    [InlineData("postgres", "postgres")]
    [InlineData("postgresql", "postgres")]
    [InlineData("pgsql", "postgres")]
    [InlineData("oracle", "oracle")]
    [InlineData("sqlite", "sqlite")]
    [InlineData("SQLite", "sqlite")]
    public void 方言拼写应归一到统一口径(string input, string expected)
        => Assert.Equal(expected, SchedulingDialects.Normalize(input));

    [Fact]
    public void 未知方言应拒绝并提示可选值()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => SchedulingDialects.Normalize("mongo"));
        Assert.Contains("mongo", exception.Message);
        Assert.Contains("mysql/sqlserver/postgres/oracle/sqlite", exception.Message);
    }

    [Theory]
    [InlineData("mysql", DataType.MySql)]
    [InlineData("mssql", DataType.SqlServer)]
    [InlineData("postgresql", DataType.PostgreSQL)]
    [InlineData("oracle", DataType.Oracle)]
    [InlineData("sqlite", DataType.Sqlite)]
    public void 归一后的方言应映射到一致的FreeSql数据类型(string provider, DataType expected)
        => Assert.Equal(expected, SchedulingDialects.ToDataType(provider));

    [Theory]
    [InlineData("mysql", true, false)]
    [InlineData("MySQL", true, false)]
    [InlineData("sqlite", false, true)]
    [InlineData("mssql", false, false)]
    public void 方言特例判定应跟随拼写归一(string provider, bool isMySql, bool isSqlite)
    {
        Assert.Equal(isMySql, SchedulingDialects.IsMySql(provider));
        Assert.Equal(isSqlite, SchedulingDialects.IsSqlite(provider));
    }
}
