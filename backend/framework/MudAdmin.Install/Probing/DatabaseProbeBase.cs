using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Persistence.FreeSql.Install;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;

namespace MudAdmin.Install;

/// <summary>
/// 各方言探针的共享实现：探测连接构建、元数据查询、安装标记、自有表判定与"库是否存在"探活。
/// 子类只需实现自身方言的 <see cref="IDatabaseProbe.ProbeAsync"/>。
/// </summary>
public abstract partial class DatabaseProbeBase : IDatabaseProbe
{
    /// <summary>已安装状态校正的"库是否存在"探活上限：网络不可达时不让启动流程与状态接口长时间挂住。</summary>
    private static readonly TimeSpan DatabaseExistsProbeTimeout = TimeSpan.FromSeconds(5);

    /// <summary>探活用连接超时：必须短于探活上限，让驱动先失败并给出明确超时，而不是被外层 CTS 中途取消。</summary>
    private const int DatabaseExistsConnectTimeoutSeconds = 4;

    private readonly InstallOptions _options;
    private readonly ILogger _logger;

    protected DatabaseProbeBase(IOptions<InstallOptions> options, ILogger logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    /// <inheritdoc />
    public abstract string Provider { get; }

    /// <inheritdoc />
    public abstract Task<DatabaseProbeResult> ProbeAsync(DbSpec database, CancellationToken cancellationToken);

    /// <summary>安装期探测实例：必须保留参数化（FreeSql 默认行为），否则占位符不会被登记。</summary>
    protected static IFreeSql BuildProbeSql(string connectionString, string provider)
        => InstallDatabaseFactory.CreateProbe(provider, connectionString);

    /// <inheritdoc />
    public async Task<bool> DatabaseExistsAsync(DbSpec database, CancellationToken cancellationToken)
    {
        var sql = InstallProbeSql.DatabaseExists(database.Provider, database.Database);
        if (sql is null)
        {
            return true;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(DatabaseExistsProbeTimeout);
        try
        {
            // 连接维护库（不带目标库）：MySQL 目标库不存在时也能连上并读 information_schema
            using var fsql = BuildProbeSql(
                InstallConnectionString.BuildDatabaseConnectionString(
                    database, includeDatabase: false,
                    connectTimeoutSeconds: DatabaseExistsConnectTimeoutSeconds),
                database.Provider);
            var value = await fsql.Ado.ExecuteScalarAsync(sql, cancellationToken: timeout.Token);
            return InstallProbeSql.ToInt32(value) > 0;
        }
        catch (Exception ex) when (cancellationToken.IsCancellationRequested
                                   && ContainsException<OperationCanceledException>(ex))
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (Exception ex) when (IsProbeTimeout(ex, timeout, cancellationToken))
        {
            // 超时按库仍存在处理，只记一句告警不打印堆栈，避免状态接口轮询时刷屏
            Log.LogDatabaseExistsTimedOut(_logger, database.Provider, database.Host, database.Port);
            return true;
        }
        catch (Exception ex)
        {
            Log.LogDatabaseExistsFailed(_logger, ex, database.Provider, database.Host, database.Port);
            return true;
        }
    }

    private static bool IsProbeTimeout(Exception ex, CancellationTokenSource timeout, CancellationToken caller)
    {
        if (caller.IsCancellationRequested)
        {
            return false;
        }

        if (ContainsException<TimeoutException>(ex))
        {
            return true;
        }

        return timeout.IsCancellationRequested && ContainsException<OperationCanceledException>(ex);
    }

    private static bool ContainsException<TException>(Exception ex) where TException : Exception
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            if (current is TException)
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public async Task<bool> OnlyEmptyOwnTablesAsync(DbSpec database, CancellationToken cancellationToken)
    {
        try
        {
            using var fsql = BuildProbeSql(
                InstallConnectionString.BuildDatabaseConnectionString(database, includeDatabase: true), database.Provider);
            var tables = await ListTablesAsync(fsql, database, cancellationToken);
            if (tables.Count == 0)
            {
                return true;
            }

            var own = OwnTableNames(fsql);
            // Quartz AdoJobStore 表（QRTZ_ 前缀）同属本系统部署，允许随安装继续
            foreach (var table in tables)
            {
                if (!own.Contains(table) && !table.StartsWith("qrtz_", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                var rows = await fsql.Ado.ExecuteScalarAsync(InstallProbeSql.HasRows(database.Provider, table),
                    cancellationToken: cancellationToken);
                if (rows is not null)
                {
                    return false;
                }
            }

            return true;
        }
        catch (Exception ex)
        {
            Log.LogReadTableFailed(_logger, ex);
            return false;
        }
    }

    protected static async Task<int> CountTablesAsync(IFreeSql fsql, DbSpec database,
        CancellationToken cancellationToken)
    {
        var value = await fsql.Ado.ExecuteScalarAsync(InstallProbeSql.CountTables(database.Provider, database.Database),
            cancellationToken: cancellationToken);
        return InstallProbeSql.ToInt32(value);
    }

    protected static async Task<List<string>> ListTablesAsync(IFreeSql fsql, DbSpec database,
        CancellationToken cancellationToken)
    {
        var rows = await fsql.Ado.QueryAsync<string>(InstallProbeSql.ListTables(database.Provider, database.Database),
            cancellationToken: cancellationToken);
        return rows.Where(name => !string.IsNullOrWhiteSpace(name)).ToList();
    }

    /// <summary>检查安装标记；Oracle 的表/列名由 FreeSql 以小写引号创建，需保持大小写。</summary>
    protected static async Task<bool> HasInstallMarkerAsync(IFreeSql fsql, string provider,
        CancellationToken cancellationToken)
    {
        try
        {
            var marker = await fsql.Ado.ExecuteScalarAsync(InstallProbeSql.InstallMarker(provider),
                cancellationToken: cancellationToken);
            return InstallProbeSql.ToInt32(marker) > 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>本系统显式映射的表名集合（取该实例的映射快照，不连库）。</summary>
    private HashSet<string> OwnTableNames(IFreeSql fsql)
    {
        var names = fsql.TableNames().Values.ToList();
        if (names.Count == 0)
        {
            // 映射尚未在该实例配置（极端情形）：用内存库构建一次元数据
            using var meta = BuildProbeSql("Data Source=:memory:", "sqlite");
            meta.ConfigureEntityMappings(typeof(FreeSqlEntityMappings).Assembly, _options.ModuleAssemblies);
            names = meta.TableNames().Values.ToList();
        }

        return new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "读取目标库表清单失败，按存在陌生表处理")]
        public static partial void LogReadTableFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "已安装状态校正探活失败（按库仍存在处理）：{Provider} {Host}:{Port}")]
        public static partial void LogDatabaseExistsFailed(ILogger logger, Exception exception, string provider,
            string host, int port);

        [LoggerMessage(Level = LogLevel.Warning, Message = "已安装状态校正探活超时（按库仍存在处理）：{Provider} {Host}:{Port}")]
        public static partial void LogDatabaseExistsTimedOut(ILogger logger, string provider, string host, int port);
    }
}
