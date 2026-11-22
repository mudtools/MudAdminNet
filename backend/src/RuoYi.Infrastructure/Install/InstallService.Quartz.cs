using System.Text;
using System.Text.RegularExpressions;

using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

using RuoYi.SharedKernel.Options;

namespace RuoYi.Infrastructure.Install;

/// <summary>
/// Quartz 持久化表初始化：<c>db/quartz</c> 下的方言脚本以嵌入资源随 Infrastructure 发布，
/// 安装时按 <c>Scheduling</c> 配置选择对应脚本执行；已安装库切换 AdoJobStore 时由
/// <see cref="Scheduling.QuartzSchemaInitializer"/> 在启动期补建，避免"QRTZ_* 表缺失、调度器起不来"。
/// </summary>
public sealed partial class InstallService
{
    private const string QuartzResourcePrefix = "RuoYi.Infrastructure.Install.Quartz.QRTZ_";

    private static readonly Regex SqlServerGoSeparator = new(@"(?im)^\s*GO\s*$", RegexOptions.Compiled);
    private static readonly Regex SqlServerDatabasePlaceholder = new(@"(?im)^\s*USE\s+\[enter_db_name_here\]\s*;?\s*$", RegexOptions.Compiled);
    private static readonly Regex OracleBlockSeparator = new(@"(?im)^\s*/\s*$", RegexOptions.Compiled);

    /// <summary>
    /// 初始化 QRTZ_* 表：仅 <c>Scheduling:UseAdoStore=true</c> 时执行；
    /// 连接串优先 <c>Scheduling:ConnectionString</c>，未配置时回落到本次安装的数据库（调度与业务共库）。
    /// </summary>
    private async Task<string> InitializeQuartzSchemaAsync(DbSpec database, CancellationToken cancellationToken)
    {
        var scheduling = _configuration.GetSection("Scheduling").Get<SchedulingOptions>() ?? new SchedulingOptions();
        if (!scheduling.UseAdoStore)
        {
            return "；调度使用 RAMJobStore（UseAdoStore=false），跳过 QRTZ 表初始化";
        }

        var useSchedulingConnection = !string.IsNullOrWhiteSpace(scheduling.ConnectionString);
        var provider = NormalizeQuartzProvider(useSchedulingConnection ? scheduling.AdoProvider : database.Provider);
        var connectionString = useSchedulingConnection
            ? scheduling.ConnectionString
            : BuildDatabaseConnectionString(database, includeDatabase: true);

        if (provider == "mysql"
            && !connectionString.Replace(" ", string.Empty).Contains("AllowUserVariables", StringComparison.OrdinalIgnoreCase))
        {
            // 脚本用 SET @var + PREPARE 实现可重复执行，MySqlConnector 默认不允许用户变量
            connectionString += ";AllowUserVariables=True";
        }

        var statements = SplitQuartzScript(LoadQuartzScript(provider), provider);
        var dataType = provider == "postgres" ? DataType.PostgreSQL : ToDataType(provider);

        try
        {
            using var fsql = new FreeSqlBuilder()
                .UseConnectionString(dataType, connectionString)
                .UseAutoSyncStructure(false)
                .Build();

            foreach (var statement in statements)
            {
                await fsql.Ado.ExecuteNonQueryAsync(statement, cancellationToken: cancellationToken);
            }
        }
        catch (Exception ex)
        {
            Log.LogError1(_logger, ex, provider);
            throw new InstallStepException(InstallSteps.Schema,
                $"调度持久化表初始化失败（{provider}）：{ex.Message}",
                "请检查 Scheduling:ConnectionString 是否可连接、账号是否有建表权限；也可先用 db/quartz 下对应脚本手工建表后重试。",
                ex);
        }

        var source = useSchedulingConnection ? "Scheduling:ConnectionString" : "安装数据库";
        return $"；QRTZ 调度表已初始化（{provider}，{source}）";
    }

    /// <summary>把文件后缀的方言名统一成 <c>db/quartz</c> 的脚本命名：mysql/sqlserver/postgres/oracle/sqlite。</summary>
    internal static string NormalizeQuartzProvider(string provider) => provider.Trim().ToLowerInvariant() switch
    {
        "mysql" => "mysql",
        "sqlserver" or "mssql" => "sqlserver",
        "postgres" or "postgresql" or "pgsql" => "postgres",
        "oracle" => "oracle",
        "sqlite" => "sqlite",
        _ => throw new InstallStepException(InstallSteps.Schema,
            $"不支持的调度持久化数据库类型：{provider}",
            "请将 Scheduling:AdoProvider 配置为 mysql/sqlserver/postgres/oracle/sqlite。")
    };

    internal static string LoadQuartzScript(string provider)
    {
        var resourceName = $"{QuartzResourcePrefix}{provider}.sql";
        using var stream = typeof(InstallService).Assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            throw new InstallStepException(InstallSteps.Schema,
                $"缺少调度建表脚本：{resourceName}",
                "请确认 db/quartz 下脚本完整后重新构建发布。");
        }

        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    internal static List<string> SplitQuartzScript(string script, string provider)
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

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "调度持久化表初始化失败（{Provider}）")]
        public static partial void LogError1(ILogger logger, Exception exception, string provider);

    }
}
