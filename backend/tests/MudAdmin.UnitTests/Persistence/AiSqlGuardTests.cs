using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.Persistence;

/// <summary>
/// 只读 SQL 词法门（FR-D.2）：SELECT/WITH 白名单、多语句拒绝、注释/字符串夹带绕过识别。
/// </summary>
public sealed class AiSqlGuardTests
{
    [Theory]
    [InlineData("SELECT * FROM sys_user")]
    [InlineData("  select Id, Name from sys_user where Id = 1  ")]
    [InlineData("SELECT 1;")]
    [InlineData("WITH c AS (SELECT 1 AS x) SELECT x FROM c")]
    [InlineData("SELECT 'insert into drop' AS note")]
    [InlineData("SELECT 1 /* delete from t */ AS v")]
    [InlineData("SELECT [delete] FROM [update]")]
    public void 合法只读SQL应通过(string sql)
        => AiSqlGuard.EnsureReadOnly(sql);

    [Theory]
    [InlineData("", "SQL 不能为空")]
    [InlineData("   ", "SQL 不能为空")]
    [InlineData("INSERT INTO t VALUES (1)", "仅允许 SELECT")]
    [InlineData("DELETE FROM t", "仅允许 SELECT")]
    [InlineData("UPDATE t SET a = 1", "仅允许 SELECT")]
    [InlineData("DROP TABLE t", "仅允许 SELECT")]
    [InlineData("EXEC sp_who", "仅允许 SELECT")]
    [InlineData("SELECT 1; DROP TABLE t", "禁止多语句")]
    [InlineData("SELECT * INTO new_table FROM t", "含非只读关键字")]
    [InlineData("SELECT load_file('/etc/passwd')", "含非只读关键字")]
    [InlineData("SELECT xp_cmdshell('dir')", "含非只读关键字")]
    [InlineData("SELECT dbo.sp_help", "含非只读关键字")]
    [InlineData("SELECT 'x'; DELETE FROM t --", "禁止多语句")]
    public void 非法SQL应给出可读拒绝(string sql, string expectedMessage)
    {
        var exception = Assert.Throws<DomainException>(() => AiSqlGuard.EnsureReadOnly(sql));

        Assert.Contains(expectedMessage, exception.Message);
    }

    [Fact]
    public void 字符串字面量中的写关键字不算危险()
    {
        AiSqlGuard.EnsureReadOnly("SELECT '-- not a comment' AS a, '/* neither */' AS b");
    }
}
