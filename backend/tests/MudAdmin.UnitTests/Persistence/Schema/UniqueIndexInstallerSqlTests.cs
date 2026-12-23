using FreeSql;

using Microsoft.Extensions.Logging.Abstractions;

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

    /// <summary>
    /// 发起回执唯一索引安装失败必须抛致命异常：否则同键并发会绕过数据库兜底，产生重复实例。
    /// </summary>
    [Fact]
    public async Task 发起回执索引安装失败时抛出致命异常()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"mud-uk-fatal-{Guid.NewGuid():N}.db");
        IFreeSql? fsql = null;
        try
        {
            fsql = new FreeSqlBuilder()
                .UseConnectionString(DataType.Sqlite, $"Data Source={dbPath}")
                .Build();
            // 办理回执索引正常；发起回执列名缺失，建索引必然失败
            await fsql.Ado.ExecuteNonQueryAsync(
                "CREATE TABLE flow_task_write_receipt (user_id INTEGER, idempotency_key TEXT)");
            await fsql.Ado.ExecuteNonQueryAsync(
                "CREATE TABLE flow_start_write_receipt (bad_column TEXT)");

            var exception = await Assert.ThrowsAsync<UniqueIndexInstaller.CriticalUniqueIndexInstallException>(
                () => UniqueIndexInstaller.InstallAsync(fsql, NullLogger.Instance, CancellationToken.None));

            Assert.Contains("流程发起幂等唯一索引安装失败", exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            // 先释放连接再删文件，否则 SQLite 仍持有句柄导致删除失败
            fsql?.Dispose();
            File.Delete(dbPath);
        }
    }
}
