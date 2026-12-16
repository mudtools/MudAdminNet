using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MudAdmin.Install;

/// <summary>MySQL 探测：版本必须为 8.x；库字符集必须是 utf8mb4；回报现有表数与安装标记。</summary>
public sealed class MySqlDatabaseProbe(IOptions<InstallOptions> options, ILogger<MySqlDatabaseProbe> logger)
    : DatabaseProbeBase(options, logger)
{
    /// <inheritdoc />
    public override string Provider => "mysql";

    /// <inheritdoc />
    public override async Task<DatabaseProbeResult> ProbeAsync(DbSpec database, CancellationToken cancellationToken)
    {
        using var server = BuildProbeSql(
            InstallConnectionString.BuildDatabaseConnectionString(database, includeDatabase: false), "mysql");
        var version = InstallProbeSql.ToText(await server.Ado.ExecuteScalarAsync("SELECT VERSION()",
            cancellationToken: cancellationToken));
        if (!version.StartsWith("8.", StringComparison.Ordinal))
        {
            return new DatabaseProbeResult(false, "当前仅支持 MySQL 8，请升级或更换数据库实例",
                version, "请使用 MySQL 8.0 及以上版本的数据库。", "version", version);
        }

        var name = InstallProbeSql.SqlLiteral(database.Database);
        var exists = InstallProbeSql.ToInt32(await server.Ado.ExecuteScalarAsync(
            $"SELECT COUNT(1) FROM information_schema.SCHEMATA WHERE SCHEMA_NAME = {name}",
            cancellationToken: cancellationToken)) > 0;
        if (!exists && !database.AutoCreate)
        {
            return new DatabaseProbeResult(false, "数据库不存在，请先创建或勾选自动创建",
                null, "请让运维创建数据库，或返回上一步勾选“数据库不存在时自动创建”。", "data", version, false, 0);
        }

        var tableCount = 0;
        var installed = false;
        if (exists)
        {
            var charset = InstallProbeSql.ToText(await server.Ado.ExecuteScalarAsync(
                $"SELECT DEFAULT_CHARACTER_SET_NAME FROM information_schema.SCHEMATA WHERE SCHEMA_NAME = {name}",
                cancellationToken: cancellationToken));
            if (!string.Equals(charset, "utf8mb4", StringComparison.OrdinalIgnoreCase))
            {
                return new DatabaseProbeResult(false, "数据库字符集不是 utf8mb4",
                    $"当前字符集：{charset}", "请让运维将数据库字符集调整为 utf8mb4，或使用新的数据库。", "charset", version);
            }

            using var target = BuildProbeSql(
                InstallConnectionString.BuildDatabaseConnectionString(database, includeDatabase: true), "mysql");
            tableCount = await CountTablesAsync(target, database, cancellationToken);
            installed = tableCount > 0 && await HasInstallMarkerAsync(target, "mysql", cancellationToken);
        }

        var detail = $"MySQL {version}；数据库{(exists ? "已存在" : "将自动创建")}；字符集 utf8mb4；现有表 {tableCount} 张";
        return new DatabaseProbeResult(true, "连接成功", detail, null, "ok", version, installed, tableCount);
    }
}
