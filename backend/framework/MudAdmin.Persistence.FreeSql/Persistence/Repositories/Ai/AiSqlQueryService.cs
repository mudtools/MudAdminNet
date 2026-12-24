using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

using FreeSql;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Security;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 只读 SQL 查询实现（FR-D.2）：解析管理端配置的数据源，做 SELECT-only 词法校验、SSRF 公网校验，
/// 再以独立 FreeSql 实例执行并截断结果。数据库账号自身的只读权限是第二道防线。
/// 查询类故障统一落入契约的 <see cref="AiSqlQueryResult.Error"/>，仅调用方取消时向上抛。
/// </summary>
internal sealed partial class AiSqlQueryService(
    IAiDataSourceRepository repository,
    ILogger<AiSqlQueryService> logger) : IAiSqlQueryService
{
    /// <summary>单次查询墙钟上限（秒）；超时即终止并释放连接。</summary>
    internal const int TimeoutSeconds = 15;

    private static readonly Regex HostValue = new(
        @"(?:^|;)\s*(?:server|host|data\s*source|datasource)\s*=\s*([^;]*)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public async Task<AiSqlQueryResult> QueryAsync(long dataSourceId, string sql, CancellationToken ct = default)
    {
        try
        {
            // 语法门在任何连接之前：非法 SQL 不产生出站、不解析数据源
            AiSqlGuard.EnsureReadOnly(sql);

            var dataSource = await repository.GetAsync(dataSourceId, ct);
            if (dataSource is null)
            {
                return Fail("数据源不存在或已停用");
            }
            if (!dataSource.Enabled)
            {
                return Fail("数据源已停用");
            }

            if (!dataSource.ReadOnly)
            {
                return Fail("数据源未标记为只读，拒绝执行查询");
            }

            var connectionString = dataSource.ConnectionSecret;
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                return Fail("数据源未配置连接凭证");
            }

            var dataType = ResolveDataType(dataSource.Provider);
            await EnsureHostAllowedAsync(dataSource.Provider, connectionString, ct);

            using var freeSql = new FreeSqlBuilder()
                .UseConnectionString(dataType, connectionString)
                .Build();

            var queryTask = freeSql.Ado.CommandFluent(sql).ExecuteDataTableAsync(ct);
            var timeoutTask = Task.Delay(TimeSpan.FromSeconds(TimeoutSeconds), ct);
            var completed = await Task.WhenAny(queryTask, timeoutTask);
            if (completed != queryTask)
            {
                Log.LogSqlQueryTimeout(logger, dataSourceId, TimeoutSeconds);
                return new AiSqlQueryResult(Array.Empty<string>(), Array.Empty<IReadOnlyList<string>>(), 0,
                    $"SQL 查询超过 {TimeoutSeconds} 秒被强制终止");
            }

            var table = await queryTask;
            return Materialize(table);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogSqlQueryFailed(logger, dataSourceId, ex);
            // 不向工具侧回传底层异常文本（可能含连接串/内部结构），详情仅落服务端日志
            return new AiSqlQueryResult(Array.Empty<string>(), Array.Empty<IReadOnlyList<string>>(), 0,
                "SQL 查询执行失败（详见服务端日志）");
        }
    }

    private static AiSqlQueryResult Fail(string message)
        => new(Array.Empty<string>(), Array.Empty<IReadOnlyList<string>>(), 0, message);

    private static DataType ResolveDataType(string provider) => provider switch
    {
        "sqlite" => DataType.Sqlite,
        "mysql" => DataType.MySql,
        "postgresql" => DataType.PostgreSQL,
        "sqlserver" => DataType.SqlServer,
        _ => throw new SharedKernel.Exceptions.DomainException("数据源提供者不受支持")
    };

    private static AiSqlQueryResult Materialize(DataTable table)
    {
        var columns = table.Columns.Cast<DataColumn>()
            .Select(column => column.ColumnName)
            .ToList();

        var rows = new List<IReadOnlyList<string>>();
        foreach (DataRow row in table.Rows)
        {
            if (rows.Count >= AiSqlQueryLimits.MaxRows)
            {
                break;
            }

            rows.Add(columns.Select(column =>
            {
                var value = row[column];
                return value is DBNull or null
                    ? string.Empty
                    : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
            }).ToList());
        }

        return new AiSqlQueryResult(columns, rows, rows.Count);
    }

    /// <summary>SSRF 防护：SQLite 为本地文件库跳过；其余解析主机并确认全部地址均为公网。</summary>
    private static async Task EnsureHostAllowedAsync(string provider, string connectionString, CancellationToken ct)
    {
        if (string.Equals(provider, "sqlite", StringComparison.Ordinal))
        {
            return;
        }

        var match = HostValue.Match(connectionString);
        if (!match.Success)
        {
            throw new SharedKernel.Exceptions.DomainException("连接凭证缺少主机信息，拒绝解析");
        }

        var host = match.Groups[1].Value.Trim();
        if (host.StartsWith('('))
        {
            // SQL Server 连接串的额外参数形式，不视为可安全解析的主机
            throw new SharedKernel.Exceptions.DomainException("无法安全解析数据源主机");
        }

        var comma = host.IndexOf(',');
        if (comma > 0)
        {
            host = host[..comma].Trim();
        }

        host = host.Trim('[', ']').Trim();
        if (host.StartsWith("tcp:", StringComparison.OrdinalIgnoreCase))
        {
            host = host["tcp:".Length..].Trim();
        }

        if (IPAddress.TryParse(host, out var literal))
        {
            PublicAddressGuard.EnsureAllPublic(host, [literal], "SQL 数据源");
            return;
        }

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, ct);
            if (addresses.Length == 0)
            {
                throw new SharedKernel.Exceptions.DomainException($"SQL 数据源地址无法解析：{host}");
            }
            PublicAddressGuard.EnsureAllPublic(host, addresses, "SQL 数据源");
        }
        catch (SocketException)
        {
            throw new SharedKernel.Exceptions.DomainException($"SQL 数据源地址无法解析：{host}");
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "SQL 查询超时：数据源 {DataSourceId} 超过 {TimeoutSeconds} 秒")]
        public static partial void LogSqlQueryTimeout(ILogger<AiSqlQueryService> logger, long dataSourceId,
            int timeoutSeconds);

        [LoggerMessage(Level = LogLevel.Error, Message = "SQL 查询失败：数据源 {DataSourceId}")]
        public static partial void LogSqlQueryFailed(ILogger<AiSqlQueryService> logger, long dataSourceId,
            Exception exception);
    }
}
