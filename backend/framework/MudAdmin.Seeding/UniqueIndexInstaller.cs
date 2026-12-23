using System.Globalization;

using Microsoft.Extensions.Logging;

namespace MudAdmin.Seeding;

/// <summary>
/// 业务唯一索引幂等安装（应用层先查后插的 TOCTOU 数据库兜底）。
/// FreeSql FluentApi 不支持唯一索引声明、实体特性违反 Domain 禁 ORM 门禁，
/// 故以启动 Ado DDL 方式安装（与模块种子自动补种同时机执行，数据库不可用时只记日志）。
/// 复合唯一键含 del_flag：墓碑行占用唯一键的问题由各仓储插入前墓碑清理（PurgeDeletedAsync）解决。
/// </summary>
internal static partial class UniqueIndexInstaller
{
    /// <summary>
    /// 幂等回执唯一索引安装失败：必须中止启动，否则同键并发会退化为重复发起 / 重复办理。
    /// 由 <see cref="StartupDataSynchronizer"/> 与 <see cref="ModuleSeedSyncHostedService"/> 放行传播。
    /// </summary>
    internal sealed class CriticalUniqueIndexInstallException(string message, Exception innerException)
        : InvalidOperationException(message, innerException);

    private static readonly (string Table, string Name, string Columns)[] Indexes =
    [
        ("sys_user", "uk_sys_user_user_name_del_flag", "user_name, del_flag"),
        ("sys_role", "uk_sys_role_role_key_del_flag", "role_key, del_flag"),
        ("sys_post", "uk_sys_post_post_code_del_flag", "post_code, del_flag"),
        ("sys_dept", "uk_sys_dept_parent_name_del_flag", "parent_id, dept_name, del_flag"),
        // 流程表单：一表一义后表头按编码唯一、版本按 (form_id, version) 唯一；
        // 草稿删除为物理删除，唯一键无需带 del_flag
        ("flow_form", "uk_flow_form_code", "form_code"),
        ("flow_form_version", "uk_flow_form_version", "form_id, version"),
        // 发起范围已迁到统一授权表 sys_resource_grant（唯一索引 uk_resource_grant_subject 由实体映射声明），
        // 旧 flow_start_scope 表的 uk_flow_start_scope 条目已随表下线删除，否则每次启动都会因表不存在刷告警。
        // 单据投影：一个流程实例至多一张单据（发起/办理 upsert 的并发兜底）
        ("flow_form_data", "uk_flow_form_data_instance", "instance_id"),
        // 同一业务同时只允许一条运行中实例；终态清空 active_business_key 后可重新发起
        ("flow_instance", "uk_flow_instance_active_business", "active_business_key"),
        // 流程令牌：同一汇聚组内一条分支最多一条等待令牌；完成/取消置 NULL 后自动退出约束
        ("flow_token", "uk_flow_token_join", "instance_id, join_group, branch_key"),
        // 移动办理稳定幂等：同一用户同一键只保留一条回执，安装失败会破坏重复办理语义
        ("flow_task_write_receipt", TaskWriteReceiptUniqueIndex, "user_id, idempotency_key"),
        // 流程发起稳定幂等：同一用户同一键只发起一次，安装失败会破坏重复发起语义
        ("flow_start_write_receipt", StartWriteReceiptUniqueIndex, "user_id, idempotency_key"),
        // 触发器/连接器：编码在存活行内唯一（墓碑行由仓储插入前清理）
        ("flow_trigger", "uk_flow_trigger_code_del_flag", "code, del_flag"),
        ("flow_connector", "uk_flow_connector_code_del_flag", "code, del_flag"),
        // 触发器执行记录：同一触发器的幂等键唯一，并发/重放由数据库收敛
        ("flow_trigger_record", "uk_flow_trigger_record_dedupe", "trigger_id, dedupe_key"),
        // EVENT 观察按发件箱 + 触发器唯一入队，重复观察不会产生第二条投递
        ("flow_trigger_delivery", "uk_flow_trigger_delivery_outbox_trigger", "outbox_id, trigger_id"),
        // 单据规则：编码逻辑删除后墓碑清理 + 唯一键兜底；计数器一规则一行
        ("sys_bill_rule", "uk_sys_bill_rule_code_del_flag", "rule_code, del_flag"),
        ("sys_bill_rule_sequence", "uk_sys_bill_rule_sequence_rule", "rule_id"),
        // 业务敏感词：术语/别名各自唯一；规则只停用不删除，del_flag 恒为 0，等价于全表唯一
        ("sys_sensitive_term_rule", "uk_sys_sensitive_term_rule_term_del_flag", "term, del_flag"),
        ("sys_sensitive_term_rule", "uk_sys_sensitive_term_rule_alias_del_flag", "alias, del_flag"),
    ];

    private const string TaskWriteReceiptUniqueIndex = "uk_flow_task_write_receipt_user_key";

    private const string StartWriteReceiptUniqueIndex = "uk_flow_start_write_receipt_user_key";

    public static async Task InstallAsync(IFreeSql fsql, ILogger logger, CancellationToken ct)
    {
        foreach (var (table, name, columns) in Indexes)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (fsql.Ado.DataType == DataType.Sqlite)
                {
                    await fsql.Ado.ExecuteNonQueryAsync(
                        $"CREATE UNIQUE INDEX IF NOT EXISTS {name} ON {table} ({columns})", cancellationToken: ct);
                    continue;
                }

                if (await IndexExistsAsync(fsql, table, name, ct))
                {
                    continue;
                }

                await fsql.Ado.ExecuteNonQueryAsync(BuildCreateIndexSql(fsql.Ado.DataType, table, name, columns),
                    cancellationToken: ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (name == TaskWriteReceiptUniqueIndex)
                {
                    throw new CriticalUniqueIndexInstallException(
                        "移动办理幂等唯一索引安装失败，应用拒绝启动", ex);
                }
                if (name == StartWriteReceiptUniqueIndex)
                {
                    throw new CriticalUniqueIndexInstallException(
                        "流程发起幂等唯一索引安装失败，应用拒绝启动", ex);
                }
                // 其他单个索引失败不阻断其余索引与种子补种（重复脏数据需人工清理）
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

    /// <summary>
    /// 按数据库方言生成"索引是否已存在"查询；未识别的方言返回 null（交由调用方直接尝试创建）。
    /// 表名/索引名直接内联为字面量，**不得**改用 <c>@table</c>/<c>@name</c> 占位符，原因见 <see cref="SqlLiteral"/>。
    /// </summary>
    internal static string? BuildExistsSql(DataType dataType, string table, string name)
    {
        var tableLiteral = SqlLiteral(table);
        var nameLiteral = SqlLiteral(name);
        return dataType switch
        {
            DataType.MySql => $"SELECT COUNT(1) FROM information_schema.statistics WHERE table_schema = DATABASE() AND table_name = {tableLiteral} AND index_name = {nameLiteral}",
            DataType.PostgreSQL => $"SELECT COUNT(1) FROM pg_indexes WHERE schemaname = current_schema() AND tablename = {tableLiteral} AND indexname = {nameLiteral}",
            DataType.SqlServer => $"SELECT COUNT(1) FROM sys.indexes WHERE object_id = OBJECT_ID({tableLiteral}) AND name = {nameLiteral}",
            DataType.Oracle => $"SELECT COUNT(1) FROM user_indexes WHERE UPPER(table_name) = UPPER({tableLiteral}) AND UPPER(index_name) = UPPER({nameLiteral})",
            _ => null
        };
    }

    /// <summary>
    /// 把表名/索引名（均来自本类静态清单，非外部输入）安全写成 SQL 字面量。
    /// 全局 FreeSql 配置启用了 <c>UseNoneCommandParameter(true)</c>：原始 <c>Ado.Sql</c> 的匿名对象参数
    /// 不会被登记为 DbParameter，执行时报 "Parameter '@table' must be defined"（SQLite 则静默按 NULL 处理），
    /// 表现为 4 个业务唯一索引全部安装失败。故此处只做单引号转义，不做参数化。
    /// </summary>
    private static string SqlLiteral(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";

    /// <summary>按数据库方言查询索引是否已存在；未识别的方言交由调用方直接尝试创建。</summary>
    private static async Task<bool> IndexExistsAsync(IFreeSql fsql, string table, string name, CancellationToken ct)
    {
        var sql = BuildExistsSql(fsql.Ado.DataType, table, name);
        if (sql is null)
        {
            return false;
        }

        var count = await fsql.Ado.ExecuteScalarAsync(sql, cancellationToken: ct);
        return Convert.ToInt32(count ?? 0, CultureInfo.InvariantCulture) > 0;
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "唯一索引 {IndexName} 安装失败（表 {Table}）")]
        public static partial void LogWarning1(ILogger logger, Exception exception, string indexName, string table);

    }
}