using System.Text;
using System.Text.RegularExpressions;

namespace MudAdmin.Platform.Scheduling.Persistence;

/// <summary>
/// Quartz 持久化建表脚本访问：<c>db/quartz</c> 下的方言脚本以嵌入资源随 Platform 分发。
/// 安装向导与启动期自愈共用同一份解析规则，避免两处对 GO / "/" / 分号的切分口径漂移。
/// </summary>
public static partial class QuartzScripts
{
    // 资源名前缀必须与 MudAdmin.Platform.Scheduling.csproj 的 EmbeddedResource LogicalName 完全一致
    private const string QuartzResourcePrefix = "MudAdmin.Platform.Scheduling.Quartz.QRTZ_";

    /// <summary>
    /// 嵌入式方言脚本里的默认表前缀（db/quartz 的脚本以 QRTZ_ 写死，切分后按实际前缀重写）。
    /// </summary>
    public const string DefaultTablePrefix = "QRTZ_";

    /// <summary>
    /// 把脚本里的默认前缀重写为目标前缀（如镜像调度器 QRTZ_AI_）。
    /// 嵌入式脚本统一按 QRTZ_ 编写，运行时表前缀由 <c>Scheduling:TablePrefix</c> 决定；
    /// 不重写会导致"表已按 QRTZ_ 建好、Quartz 却去读 QRTZ_AI_*"的启动失败（多执行端拆分后必现）。
    /// </summary>
    /// <remarks>
    /// 必须忽略大小写：各方言脚本的前缀写法不统一——MySQL / SQL Server / SQLite 写 <c>QRTZ_</c>，
    /// PostgreSQL 与 Oracle 的 DDL 写未加引号的小写 <c>qrtz_</c>（由数据库折叠成小写/大写）。
    /// 按 Ordinal 替换会漏掉后者：脚本被原样执行，于是"重建了主前缀的表、镜像前缀依然缺表"，
    /// 调度器初始化时以 <c>QRTZ_AI_JOB_DETAILS 不存在</c> 启动失败（PostgreSQL 下还会顺带 DROP 主前缀表）。
    /// </remarks>
    public static string RewriteTablePrefix(string script, string tablePrefix)
    {
        if (string.IsNullOrWhiteSpace(tablePrefix)
            || string.Equals(tablePrefix, DefaultTablePrefix, StringComparison.Ordinal))
        {
            return script;
        }

        // 用 MatchEvaluator 而不是替换字符串：表前缀里的 $ 不应被当作替换标记
        return DefaultTablePrefixPattern.Replace(script, _ => tablePrefix);
    }

    private static readonly Regex DefaultTablePrefixPattern = new(
        Regex.Escape(DefaultTablePrefix), RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SqlServerGoSeparator = GetSqlServerGoSeparator();
    private static readonly Regex SqlServerDatabasePlaceholder = GetSqlServerDatabasePlaceholder();
    private static readonly Regex OracleBlockSeparator = GetOracleBlockSeparator();

    /// <summary>
    /// 把文件后缀的方言名统一成 <c>db/quartz</c> 的脚本命名：mysql/sqlserver/postgres/oracle/sqlite。
    /// 归一规则唯一来源为 <see cref="SchedulingDialects.Normalize"/>。
    /// </summary>
    public static string NormalizeProvider(string provider) => SchedulingDialects.Normalize(provider);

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

    [GeneratedRegex(@"(?im)^\s*GO\s*$", RegexOptions.Compiled, "zh-CN")]
    private static partial Regex GetSqlServerGoSeparator();
    [GeneratedRegex(@"(?im)^\s*USE\s+\[enter_db_name_here\]\s*;?\s*$", RegexOptions.Compiled, "zh-CN")]
    private static partial Regex GetSqlServerDatabasePlaceholder();
    [GeneratedRegex(@"(?im)^\s*/\s*$", RegexOptions.Compiled, "zh-CN")]
    private static partial Regex GetOracleBlockSeparator();
}
