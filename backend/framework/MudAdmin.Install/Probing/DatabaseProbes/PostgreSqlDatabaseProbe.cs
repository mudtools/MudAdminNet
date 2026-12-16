using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MudAdmin.Install;

/// <summary>PostgreSQL 探测：先连维护库判定目标库是否存在，再回报版本、表数与安装标记。</summary>
public sealed class PostgreSqlDatabaseProbe(IOptions<InstallOptions> options,
    ILogger<PostgreSqlDatabaseProbe> logger) : DatabaseProbeBase(options, logger)
{
    /// <inheritdoc />
    public override string Provider => "postgresql";

    /// <inheritdoc />
    public override async Task<DatabaseProbeResult> ProbeAsync(DbSpec database, CancellationToken cancellationToken)
    {
        using var server = BuildProbeSql(
            InstallConnectionString.BuildDatabaseConnectionString(database, includeDatabase: false), "postgresql");
        var version = InstallProbeSql.ToText(await server.Ado.ExecuteScalarAsync("SHOW server_version",
            cancellationToken: cancellationToken));

        var exists = InstallProbeSql.ToInt32(await server.Ado.ExecuteScalarAsync(
            $"SELECT COUNT(1) FROM pg_database WHERE datname = {InstallProbeSql.SqlLiteral(database.Database)}",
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
            using var target = BuildProbeSql(
                InstallConnectionString.BuildDatabaseConnectionString(database, includeDatabase: true), "postgresql");
            tableCount = await CountTablesAsync(target, database, cancellationToken);
            installed = tableCount > 0 && await HasInstallMarkerAsync(target, "postgresql", cancellationToken);
        }

        var detail = $"PostgreSQL {version}；数据库{(exists ? "已存在" : "将自动创建")}；现有表 {tableCount} 张";
        return new DatabaseProbeResult(true, "连接成功", detail, null, "ok", version, installed, tableCount);
    }
}
