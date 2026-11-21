using System.Text.RegularExpressions;

using RuoYi.Infrastructure.Install;

namespace RuoYi.UnitTests;

/// <summary>
/// 安装期 QRTZ 建表脚本：db/quartz 以嵌入资源随发布包分发，各方言脚本必须能被安装器正确分段执行。
/// </summary>
public sealed class QuartzSchemaScriptTests
{
    [Theory]
    [InlineData("mysql")]
    [InlineData("sqlserver")]
    [InlineData("postgres")]
    [InlineData("oracle")]
    [InlineData("sqlite")]
    public void 嵌入脚本应存在且可切分为可执行语句(string provider)
    {
        var script = InstallService.LoadQuartzScript(provider);
        var statements = InstallService.SplitQuartzScript(script, provider);

        Assert.NotEmpty(script);
        Assert.NotEmpty(statements);
        Assert.All(statements, statement => Assert.False(string.IsNullOrWhiteSpace(statement)));
    }

    [Fact]
    public void SqlServer批处理应移除GO与占位库名()
    {
        var statements = InstallService.SplitQuartzScript(InstallService.LoadQuartzScript("sqlserver"), "sqlserver");

        Assert.DoesNotContain(statements, statement => Regex.IsMatch(statement, @"(?im)^\s*GO\s*$"));
        Assert.DoesNotContain(statements, statement => Regex.IsMatch(statement, @"(?im)^\s*USE\s+\[enter_db_name_here\]"));
        Assert.Contains(statements, statement => statement.Contains("QRTZ_JOB_DETAILS", StringComparison.Ordinal));
    }

    [Fact]
    public void Oracle的PLSQL清理块应保持整体执行()
    {
        var statements = InstallService.SplitQuartzScript(InstallService.LoadQuartzScript("oracle"), "oracle");

        Assert.Contains(statements, statement =>
            statement.Contains("DropQuartzTable", StringComparison.Ordinal)
            && statement.TrimEnd().EndsWith("END;", StringComparison.Ordinal));
        Assert.Contains(statements, statement =>
            statement.StartsWith("CREATE TABLE qrtz_job_details", StringComparison.OrdinalIgnoreCase));
    }
}
