using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MudAdmin.Install;

/// <summary>Oracle 探测：连接成功即表示服务/Schema 可用，不支持自动建库。</summary>
public sealed class OracleDatabaseProbe(IOptions<InstallOptions> options, ILogger<OracleDatabaseProbe> logger)
    : DatabaseProbeBase(options, logger)
{
    /// <inheritdoc />
    public override string Provider => "oracle";

    /// <inheritdoc />
    public override async Task<DatabaseProbeResult> ProbeAsync(DbSpec database, CancellationToken cancellationToken)
    {
        using var target = BuildProbeSql(
            InstallConnectionString.BuildDatabaseConnectionString(database, includeDatabase: true), "oracle");
        var version = InstallProbeSql.ToText(await target.Ado.ExecuteScalarAsync(
            "SELECT version FROM product_component_version WHERE product LIKE 'Oracle Database%'",
            cancellationToken: cancellationToken));

        var tableCount = await CountTablesAsync(target, database, cancellationToken);
        var installed = tableCount > 0 && await HasInstallMarkerAsync(target, "oracle", cancellationToken);

        var detail = $"Oracle {version}；Schema {database.UserName}；现有表 {tableCount} 张";
        return new DatabaseProbeResult(true, "连接成功", detail, null, "ok", version, installed, tableCount);
    }
}
