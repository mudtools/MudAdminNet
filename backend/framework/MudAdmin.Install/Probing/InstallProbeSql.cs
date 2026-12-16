using System.Globalization;

namespace MudAdmin.Install;

/// <summary>
/// 安装期探测 SQL 的纯构造（只读元数据查询与建库语句）：
/// 入参库名/表名都已过正则白名单，统一转义单引号写成字面量。
/// </summary>
public static partial class InstallProbeSql
{
    /// <summary>把已校验的库名/常量安全写成 SQL 字面量。</summary>
    public static string SqlLiteral(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    /// <summary>目标库现有业务表数量。</summary>
    public static string CountTables(string provider, string database)
        => provider switch
        {
            "sqlite" => "SELECT COUNT(1) FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'",
            "sqlserver" => "SELECT COUNT(1) FROM sys.tables WHERE is_ms_shipped = 0",
            "postgresql" => "SELECT COUNT(1) FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE'",
            "oracle" => "SELECT COUNT(1) FROM user_tables",
            _ => $"SELECT COUNT(1) FROM information_schema.TABLES WHERE TABLE_SCHEMA = {SqlLiteral(database)} AND TABLE_TYPE = 'BASE TABLE'"
        };

    /// <summary>目标库现有业务表名清单。</summary>
    public static string ListTables(string provider, string database)
        => provider switch
        {
            "sqlite" => "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'",
            "sqlserver" => "SELECT name FROM sys.tables WHERE is_ms_shipped = 0",
            "postgresql" => "SELECT table_name FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE'",
            "oracle" => "SELECT table_name FROM user_tables",
            _ => $"SELECT TABLE_NAME FROM information_schema.TABLES WHERE TABLE_SCHEMA = {SqlLiteral(database)} AND TABLE_TYPE = 'BASE TABLE'"
        };

    /// <summary>库是否存在探活：只在明确回答“不存在”时才用于状态校正；Oracle/SQLite 无法判定返回 null。</summary>
    public static string? DatabaseExists(string provider, string database)
    {
        var literal = SqlLiteral(database);
        return (provider ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "mysql" => $"SELECT COUNT(1) FROM information_schema.SCHEMATA WHERE SCHEMA_NAME = {literal}",
            "sqlserver" => $"SELECT CASE WHEN DB_ID({literal}) IS NULL THEN 0 ELSE 1 END",
            "postgresql" => $"SELECT COUNT(1) FROM pg_database WHERE datname = {literal}",
            _ => null
        };
    }

    /// <summary>单表是否有数据（方言相关的有界查询）。</summary>
    public static string HasRows(string provider, string table)
    {
        var name = table.Replace("\"", "\"\"", StringComparison.Ordinal);
        return provider.Trim().ToLowerInvariant() switch
        {
            "sqlserver" => $"SELECT TOP 1 1 FROM [{name.Replace("]", "]]", StringComparison.Ordinal)}]",
            "oracle" => $"SELECT 1 FROM \"{name}\" WHERE ROWNUM <= 1",
            "mysql" => $"SELECT 1 FROM `{name.Replace("`", "``", StringComparison.Ordinal)}` LIMIT 1",
            _ => $"SELECT 1 FROM \"{name}\" LIMIT 1"
        };
    }

    /// <summary>创建目标库（各方言一次性幂等写法；调用方需先确认库不存在）。</summary>
    public static string CreateDatabase(string provider, string database)
        => provider.Trim().ToLowerInvariant() switch
        {
            "sqlserver" => $"IF DB_ID(N'{database.Replace("'", "''", StringComparison.Ordinal)}') IS NULL CREATE DATABASE [{database}]",
            "postgresql" => $"CREATE DATABASE \"{database}\"",
            _ => $"CREATE DATABASE IF NOT EXISTS `{database}` DEFAULT CHARACTER SET utf8mb4 COLLATE utf8mb4_general_ci"
        };

    /// <summary>安装标记查询：Oracle 的表/列名由 FreeSql 以小写引号创建，需保持大小写。</summary>
    public static string InstallMarker(string provider)
    {
        var key = SqlLiteral(MudAdmin.Seeding.InstallSeedData.InstallTimeKey);
        return provider == "oracle"
            ? $"SELECT COUNT(1) FROM \"sys_config\" WHERE \"config_key\" = {key}"
            : $"SELECT COUNT(1) FROM sys_config WHERE config_key = {key}";
    }

    internal static int ToInt32(object? value)
        => Convert.ToInt32(value ?? 0, CultureInfo.InvariantCulture);

    internal static string ToText(object? value)
        => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
}
