using System.Text.RegularExpressions;

using MudAdmin.Install;
using MudAdmin.Seeding;

using MudAdmin.Platform.Scheduling.Broadcast;
using MudAdmin.Platform.Scheduling.Composition;
using MudAdmin.Platform.Scheduling.Execution;
using MudAdmin.Platform.Scheduling.Hosting;
using MudAdmin.Platform.Scheduling.Instances;
using MudAdmin.Platform.Scheduling.Jobs;
using MudAdmin.Platform.Scheduling.Management;
using MudAdmin.Platform.Scheduling.Persistence;

namespace MudAdmin.UnitTests.Platform.Scheduling;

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
        var script = QuartzScripts.Load(provider);
        var statements = QuartzScripts.Split(script, provider);

        Assert.NotEmpty(script);
        Assert.NotEmpty(statements);
        Assert.All(statements, statement => Assert.False(string.IsNullOrWhiteSpace(statement)));
    }

    [Fact]
    public void 镜像表前缀应重写嵌入式脚本中的默认前缀()
    {
        var script = QuartzScripts.RewriteTablePrefix(QuartzScripts.Load("sqlite"), "QRTZ_AI_");

        Assert.Contains("CREATE TABLE QRTZ_AI_JOB_DETAILS", script, StringComparison.Ordinal);
        Assert.DoesNotContain("CREATE TABLE QRTZ_JOB_DETAILS", script, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("postgres")]
    [InlineData("oracle")]
    public void 小写前缀的方言脚本也应重写为镜像前缀(string provider)
    {
        var script = QuartzScripts.RewriteTablePrefix(QuartzScripts.Load(provider), "QRTZ_AI_");

        // PostgreSQL / Oracle 的 DDL 写未加引号的小写 qrtz_（由数据库折叠大小写）：按 Ordinal 替换会全部漏掉，
        // 结果是"脚本照原样执行、建出来的还是主前缀表"，镜像调度器以缺表启动失败
        Assert.Contains("QRTZ_AI_JOB_DETAILS", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("QRTZ_AI_TRIGGERS", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("QRTZ_JOB_DETAILS", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("QRTZ_TRIGGERS", script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void 默认前缀不应改写脚本内容()
    {
        var original = QuartzScripts.Load("postgres");

        Assert.Equal(original, QuartzScripts.RewriteTablePrefix(original, QuartzScripts.DefaultTablePrefix));
        Assert.Equal(original, QuartzScripts.RewriteTablePrefix(original, " "));
    }

    [Fact]
    public void SqlServer批处理应移除GO与占位库名()
    {
        var statements = QuartzScripts.Split(QuartzScripts.Load("sqlserver"), "sqlserver");

        Assert.DoesNotContain(statements, statement => Regex.IsMatch(statement, @"(?im)^\s*GO\s*$"));
        Assert.DoesNotContain(statements, statement => Regex.IsMatch(statement, @"(?im)^\s*USE\s+\[enter_db_name_here\]"));
        Assert.Contains(statements, statement => statement.Contains("QRTZ_JOB_DETAILS", StringComparison.Ordinal));
    }

    [Fact]
    public void Oracle的PLSQL清理块应保持整体执行()
    {
        var statements = QuartzScripts.Split(QuartzScripts.Load("oracle"), "oracle");

        Assert.Contains(statements, statement =>
            statement.Contains("DropQuartzTable", StringComparison.Ordinal)
            && statement.TrimEnd().EndsWith("END;", StringComparison.Ordinal));
        Assert.Contains(statements, statement =>
            statement.StartsWith("CREATE TABLE qrtz_job_details", StringComparison.OrdinalIgnoreCase));
    }
}
