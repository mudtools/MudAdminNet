using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MudAdmin.Install;

/// <summary>SQLite 探测：文件不存在时按自动创建策略判断，存在时校验版本与安装标记。</summary>
public sealed class SqliteDatabaseProbe(IOptions<InstallOptions> options, ILogger<SqliteDatabaseProbe> logger)
    : DatabaseProbeBase(options, logger)
{
    /// <inheritdoc />
    public override string Provider => "sqlite";

    /// <inheritdoc />
    public override async Task<DatabaseProbeResult> ProbeAsync(DbSpec database, CancellationToken cancellationToken)
    {
        var path = database.Database;
        if (!File.Exists(path))
        {
            if (!database.AutoCreate)
            {
                return new DatabaseProbeResult(false, "数据库文件不存在，请先创建或勾选自动创建",
                    path, "请让运维创建数据库文件，或返回上一步勾选“数据库不存在时自动创建”。", "data");
            }

            return new DatabaseProbeResult(true, "连接成功", "SQLite 文件不存在，安装时将自动创建", null, "ok");
        }

        using var fsql = BuildProbeSql(
            InstallConnectionString.BuildDatabaseConnectionString(database, includeDatabase: true), "sqlite");
        var version = InstallProbeSql.ToText(await fsql.Ado.ExecuteScalarAsync("SELECT sqlite_version()",
            cancellationToken: cancellationToken));
        var tableCount = await CountTablesAsync(fsql, database, cancellationToken);
        var installed = tableCount > 0 && await HasInstallMarkerAsync(fsql, "sqlite", cancellationToken);

        var detail = $"SQLite {version}；数据库文件已存在；现有表 {tableCount} 张";
        return new DatabaseProbeResult(true, "连接成功", detail, null, "ok", version, installed, tableCount);
    }
}
