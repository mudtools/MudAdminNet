using System.Text;
using System.Text.RegularExpressions;

namespace MudAdmin.Platform.Scheduling.Persistence;

/// <summary>
/// Quartz 持久化建表脚本访问：<c>db/quartz</c> 下的方言脚本以嵌入资源随 Platform 分发。
/// 安装向导与启动期自愈共用同一份解析规则，避免两处对 GO / "/" / 分号的切分口径漂移。
/// </summary>
public static class QuartzScripts
{
    private const string QuartzResourcePrefix = "MudAdmin.Infrastructure.Install.Quartz.QRTZ_";

    /// <summary>
    /// 嵌入式方言脚本里的默认表前缀（db/quartz 的脚本以 QRTZ_ 写死，切分后按实际前缀重写）。
    /// </summary>
    public const string DefaultTablePrefix = "QRTZ_";

    /// <summary>
    /// 把脚本里的默认前缀重写为目标前缀（如镜像调度器 QRTZ_AI_）。
    /// 嵌入式脚本统一按 QRTZ_ 编写，运行时表前缀由 <c>Scheduling:TablePrefix</c> 决定；
    /// 不重写会导致"表已按 QRTZ_ 建好、Quartz 却去读 QRTZ_AI_*"的启动失败（多执行端拆分后必现）。
    /// </summary>
    public static string RewriteTablePrefix(string script, string tablePrefix)
    {
        if (string.IsNullOrWhiteSpace(tablePrefix)
            || string.Equals(tablePrefix, DefaultTablePrefix, StringComparison.Ordinal))
        {
            return script;
        }

        return script.Replace(DefaultTablePrefix, tablePrefix, StringComparison.Ordinal);
    }

    private static readonly Regex SqlServerGoSeparator = new(@"(?im)^\s*GO\s*$", RegexOptions.Compiled);
    private static readonly Regex SqlServerDatabasePlaceholder = new(@"(?im)^\s*USE\s+\[enter_db_name_here\]\s*;?\s*$", RegexOptions.Compiled);
    private static readonly Regex OracleBlockSeparator = new(@"(?im)^\s*/\s*$", RegexOptions.Compiled);

    /// <summary>把文件后缀的方言名统一成 <c>db/quartz</c> 的脚本命名：mysql/sqlserver/postgres/oracle/sqlite。</summary>
    public static string NormalizeProvider(string provider) => provider.Trim().ToLowerInvariant() switch
    {
        "mysql" => "mysql",
        "sqlserver" or "mssql" => "sqlserver",
        "postgres" or "postgresql" or "pgsql" => "postgres",
        "oracle" => "oracle",
        "sqlite" => "sqlite",
        _ => throw new InvalidOperationException(
            $"不支持的调度持久化数据库类型：{provider}。请将 Scheduling:AdoProvider 配置为 mysql/sqlserver/postgres/oracle/sqlite。")
    };

    /// <summary>读取指定方言的建表脚本（嵌入资源缺失时立即失败，避免半初始化）。</summary>
    public static string Load(string provider)
    {
        var resourceName = $"{QuartzResourcePrefix}{provider}.sql";
        using var stream = typeof(QuartzScripts).Assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            throw new InvalidOperationException($"缺少调度建表脚本：{resourceName}。请确认 db/quartz 下脚本完整后重新构建发布。");
        }

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>按方言切分为可逐条执行的语句列表。</summary>
    public static List<string> Split(string script, string provider)
    {
        if (provider == "sqlserver")
        {
            // GO 是 SQL Server 客户端批处理分隔符（不是 T-SQL）；连接串已选定目标库，去掉脚本里的占位库名
            return SqlServerGoSeparator.Split(SqlServerDatabasePlaceholder.Replace(script, string.Empty))
                .Select(statement => statement.Trim())
                .Where(statement => statement.Length > 0)
                .ToList();
        }

        if (provider == "oracle")
        {
            // Oracle 单条命令不支持多语句：按 SQL*Plus 的 "/" 分块；PL/SQL 块整体执行，
            // 普通 DDL 去掉末尾分号（ODP.NET 不接受尾随分号）。
            var statements = new List<string>();
            foreach (var block in OracleBlockSeparator.Split(script))
            {
                var text = block.Trim();
                if (text.Length == 0)
                {
                    continue;
                }

                if (IsOraclePlSqlBlock(text))
                {
                    statements.Add(text);
                    continue;
                }

                statements.AddRange(text.Split(';')
                    .Select(statement => statement.Trim())
                    .Where(statement => statement.Length > 0));
            }

            return statements;
        }

        // MySQL / PostgreSQL / SQLite 驱动支持一次执行多语句；MySQL 的 SET @var + PREPARE
        // 依赖同一连接会话，必须整段一次性下发。
        var single = script.Trim();
        return single.Length == 0 ? [] : [single];
    }

    private static bool IsOraclePlSqlBlock(string block)
    {
        foreach (var rawLine in block.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith("--", StringComparison.Ordinal))
            {
                continue;
            }

            return line.StartsWith("DECLARE", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("BEGIN", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }
}
