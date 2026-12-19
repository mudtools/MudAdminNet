using FreeSql;

using Quartz;

namespace MudAdmin.Platform.Scheduling.Persistence;

/// <summary>
/// 调度持久化方言的唯一来源：provider 拼写归一、FreeSql <see cref="DataType"/> 映射、
/// Quartz AdoJobStore 方言选择共用本类，避免脚本加载 / 表结构自愈 / 存储配置各写一份 switch 导致拼写漂移。
/// </summary>
internal static class SchedulingDialects
{
    public const string MySql = "mysql";
    public const string SqlServer = "sqlserver";
    public const string Postgres = "postgres";
    public const string Oracle = "oracle";
    public const string Sqlite = "sqlite";

    /// <summary>把配置拼写统一为 <c>db/quartz</c> 脚本命名口径</summary>
    public static string Normalize(string provider) => provider.Trim().ToLowerInvariant() switch
    {
        MySql => MySql,
        SqlServer or "mssql" => SqlServer,
        Postgres or "postgresql" or "pgsql" => Postgres,
        Oracle => Oracle,
        Sqlite => Sqlite,
        _ => throw new InvalidOperationException(
            $"不支持的调度持久化数据库类型：{provider}。请将 Scheduling:AdoProvider 配置为 mysql/sqlserver/postgres/oracle/sqlite。")
    };

    /// <summary>归一化后的方言 → FreeSql 数据类型（建表自愈连接复用业务库方言）</summary>
    public static DataType ToDataType(string provider) => Normalize(provider) switch
    {
        SqlServer => DataType.SqlServer,
        Postgres => DataType.PostgreSQL,
        Oracle => DataType.Oracle,
        Sqlite => DataType.Sqlite,
        _ => DataType.MySql
    };

    /// <summary>是否为 MySQL 系（脚本依赖 SET @var + PREPARE，连接串需 AllowUserVariables）</summary>
    public static bool IsMySql(string provider) =>
        string.Equals(Normalize(provider), MySql, StringComparison.Ordinal);

    /// <summary>是否为 SQLite（本地开发/测试；集群与 misfire 恢复对其不适用）</summary>
    public static bool IsSqlite(string provider) =>
        string.Equals(Normalize(provider), Sqlite, StringComparison.Ordinal);

    /// <summary>按方言配置 Quartz AdoJobStore 驱动（唯一一处方言 switch）</summary>
    public static void ConfigureStore(IPersistentStoreBuilder store, string provider, string connectionString)
    {
        switch (Normalize(provider))
        {
            case SqlServer:
                store.UseSqlServer(connectionString);
                break;
            case Postgres:
                store.UsePostgres(connectionString);
                break;
            case Oracle:
                store.UseOracle(connectionString);
                break;
            case Sqlite:
                store.UseSqlite(connectionString);
                break;
            default:
                store.UseMySqlConnector(connectionString);
                break;
        }
    }
}
