using System.Globalization;

using Microsoft.Extensions.Logging;

namespace RuoYi.Infrastructure.Install;

/// <summary>
/// 业务唯一索引幂等安装（W5/B6：应用层先查后插的 TOCTOU 数据库兜底）。
/// FreeSql FluentApi 不支持唯一索引声明、实体特性违反 Domain 禁 ORM 门禁，
/// 故以启动 Ado DDL 方式安装（与模块种子自动补种同时机执行，数据库不可用时只记日志）。
/// 复合唯一键含 del_flag：墓碑行占用唯一键的问题由各仓储插入前墓碑清理（PurgeDeletedAsync）解决。
/// </summary>
internal static partial class UniqueIndexInstaller
{
    private static readonly (string Table, string Name, string Columns)[] Indexes =
    [
        ("sys_user", "uk_sys_user_user_name_del_flag", "user_name, del_flag"),
        ("sys_role", "uk_sys_role_role_key_del_flag", "role_key, del_flag"),
        ("sys_post", "uk_sys_post_post_code_del_flag", "post_code, del_flag"),
        ("sys_dept", "uk_sys_dept_parent_name_del_flag", "parent_id, dept_name, del_flag"),
    ];

    public static async Task InstallAsync(IFreeSql fsql, ILogger logger, CancellationToken ct)
    {
        foreach (var (table, name, columns) in Indexes)
        {
            try
            {
                if (fsql.Ado.DataType == DataType.Sqlite)
                {
                    await fsql.Ado.ExecuteNonQueryAsync(
                        $"CREATE UNIQUE INDEX IF NOT EXISTS {name} ON {table} ({columns})", ct);
                    continue;
                }

                if (await IndexExistsAsync(fsql, table, name, ct))
                {
                    continue;
                }

                await fsql.Ado.ExecuteNonQueryAsync(BuildCreateIndexSql(fsql.Ado.DataType, table, name, columns), ct);
            }
            catch (Exception ex)
            {
                // 单个索引失败不阻断其余索引与种子补种（重复脏数据导致的失败属期望 fail-fast，需人工清理）
                Log.LogWarning1(logger, ex, name, table);
            }
        }
    }

    /// <summary>按数据库方言生成建索引 DDL（仅覆盖安装向导支持的 5 种数据库）。</summary>
    private static string BuildCreateIndexSql(DataType dataType, string table, string name, string columns)
    {
        var quotedColumns = string.Join(", ", columns.Split(',').Select(column => $"\"{column.Trim()}\""));
        return dataType switch
        {
            // PostgreSQL 支持 IF NOT EXISTS；SQL Server / Oracle 不支持该子句，已由 IndexExistsAsync 先行判断
            DataType.PostgreSQL => $"CREATE UNIQUE INDEX IF NOT EXISTS {name} ON {table} ({columns})",
            DataType.SqlServer => $"CREATE UNIQUE INDEX {name} ON {table} ({columns})",
            // Oracle 的表/列由 FreeSql 以小写引号创建，DDL 必须保持同样的大小写
            DataType.Oracle => $"CREATE UNIQUE INDEX {name} ON \"{table}\" ({quotedColumns})",
            _ => $"ALTER TABLE {table} ADD UNIQUE INDEX {name} ({columns})"
        };
    }

    /// <summary>按数据库方言查询索引是否已存在；未识别的方言交由调用方直接尝试创建。</summary>
    private static async Task<bool> IndexExistsAsync(IFreeSql fsql, string table, string name, CancellationToken ct)
    {
        var sql = fsql.Ado.DataType switch
        {
            DataType.MySql => @"SELECT COUNT(1) FROM information_schema.statistics
WHERE table_schema = DATABASE() AND table_name = @table AND index_name = @name",
            DataType.PostgreSQL => @"SELECT COUNT(1) FROM pg_indexes
WHERE schemaname = current_schema() AND tablename = @table AND indexname = @name",
            DataType.SqlServer => "SELECT COUNT(1) FROM sys.indexes WHERE object_id = OBJECT_ID(@table) AND name = @name",
            DataType.Oracle => "SELECT COUNT(1) FROM user_indexes WHERE UPPER(table_name) = UPPER(@table) AND UPPER(index_name) = UPPER(@name)",
            _ => null
        };

        if (sql is null)
        {
            return false;
        }

        var count = await fsql.Ado.ExecuteScalarAsync(sql, new { table, name }, ct);
        return Convert.ToInt32(count ?? 0, CultureInfo.CurrentCulture) > 0;
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "唯一索引 {IndexName} 安装失败（表 {Table}）")]
        public static partial void LogWarning1(ILogger logger, Exception exception, string indexName, string table);

    }
}