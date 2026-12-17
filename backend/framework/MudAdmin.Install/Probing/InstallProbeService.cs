using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Install;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Install;

/// <summary>
/// 安装探测总入口：按提供方选择探针、统一超时与异常收敛（原始驱动异常只写日志，对外仍是分类后的中文提示）。
/// </summary>
public sealed partial class InstallProbeService(
    IEnumerable<IDatabaseProbe> databaseProbes,
    IRedisProbe redisProbe,
    IEnumerable<IVectorStoreProbe> vectorStoreProbes,
    ILogger<InstallProbeService> logger)
{
    private readonly IReadOnlyDictionary<string, IDatabaseProbe> _databaseProbes =
        IndexProbes(databaseProbes, probe => probe.Provider, "数据库");

    private readonly IReadOnlyDictionary<string, IVectorStoreProbe> _vectorStoreProbes =
        IndexProbes(vectorStoreProbes, probe => probe.Provider, "向量存储");

    /// <summary>提供方索引：装配期即拒绝空集/重复键，避免运行到探测时才暴露配置缺失。</summary>
    private static Dictionary<string, T> IndexProbes<T>(IEnumerable<T> probes, Func<T, string> providerOf,
        string kind)
    {
        var map = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        foreach (var probe in probes)
        {
            var provider = providerOf(probe);
            if (string.IsNullOrWhiteSpace(provider))
            {
                throw new ServiceException($"{kind}探测提供方未提供类型标识");
            }
            if (!map.TryAdd(provider, probe))
            {
                throw new ServiceException($"{kind}探测提供方重复：{provider}");
            }
        }

        if (map.Count == 0)
        {
            throw new ServiceException($"未注册任何{kind}探测提供方");
        }

        return map;
    }

    /// <summary>连接并回报版本、库是否存在、现有表数与安装标记。</summary>
    public async Task<DatabaseProbeResult> ProbeDatabaseAsync(DbSpec database, CancellationToken cancellationToken)
    {
        var probe = ResolveDatabaseProbe(database.Provider);
        try
        {
            return await probe.ProbeAsync(database, cancellationToken);
        }
        catch (Exception ex)
        {
            // 原始驱动异常（如 Access denied / 版本不支持）只写日志：对外仍返回分类后的中文提示，且不含密码
            Log.LogDatabaseFailed(logger, ex, database.Provider, database.Host, database.Port, database.UserName);
            var (category, message, advice) = InstallProbeErrorDescriber.ClassifyDatabaseError(ex);
            return new DatabaseProbeResult(false, message, null, advice, category);
        }
    }

    /// <summary>网络库是否仍存在；无法判定时按"仍在"处理。</summary>
    public async Task<bool> DatabaseExistsAsync(DbSpec database, CancellationToken cancellationToken)
        => await ResolveDatabaseProbe(database.Provider).DatabaseExistsAsync(database, cancellationToken);

    /// <summary>现有表是否全部属于本系统且均为空表（出现陌生表或任一业务数据即 false）。</summary>
    public async Task<bool> OnlyEmptyOwnTablesAsync(DbSpec database, CancellationToken cancellationToken)
        => await ResolveDatabaseProbe(database.Provider).OnlyEmptyOwnTablesAsync(database, cancellationToken);

    /// <summary>缓存连通性探测。</summary>
    public Task<MudAdmin.Caching.Redis.RedisProbeResult> ProbeRedisAsync(RedisSpec redis,
        CancellationToken cancellationToken)
        => redisProbe.ProbeAsync(redis, cancellationToken);

    /// <summary>
    /// 向量存储探测总入口：BuiltIn 零依赖直接可用；PgVector 走目标库扩展检测 + 连接校验；
    /// Qdrant 走 HTTP 就绪探针。主库为 PostgreSQL 时顺带回报扩展状态，供向导展示徽标。
    /// </summary>
    public async Task<VectorStoreProbeResult> ProbeVectorStoreAsync(DbSpec database, VectorStoreSpec vector,
        CancellationToken cancellationToken)
    {
        var extension = string.Equals(database.Provider, "postgresql", StringComparison.OrdinalIgnoreCase)
            ? await ResolveVectorProbe(AiVectorStoreOptions.PgVector).DetectExtensionAsync(database, cancellationToken)
            : null;

        if (string.Equals(vector.Provider, AiVectorStoreOptions.BuiltIn, StringComparison.Ordinal))
        {
            var detail = extension is null
                ? "文本分段写入系统表（bytea），单库分段数上限取 Ai:VectorStore:BuiltInMaxChunks"
                : $"主库 {FormatExtension(extension)}；内置存储不依赖该扩展";
            return new VectorStoreProbeResult(true, "内置向量存储可用（零外部依赖）", detail, null,
                vector.Provider, extension?.Detected ?? false, extension?.Version);
        }

        var result = await ResolveVectorProbe(vector.Provider).ProbeAsync(vector, cancellationToken);

        // PgVector 的目标库可能独立于系统主库：以目标库探测结果为准，不能用主库状态覆盖
        if (string.Equals(vector.Provider, AiVectorStoreOptions.PgVector, StringComparison.Ordinal))
        {
            return result;
        }

        return result with
        {
            ExtensionDetected = extension?.Detected ?? result.ExtensionDetected,
            ExtensionVersion = extension?.Version ?? result.ExtensionVersion
        };
    }

    /// <summary>状态文件缺失/未安装时，通过当前配置的数据库识别是否已经完成安装。</summary>
    public async Task<bool> DetectInstalledDatabaseAsync(DbSpec spec, CancellationToken cancellationToken)
    {
        if (spec.IsSqlite && !File.Exists(spec.Database))
        {
            return false;
        }

        try
        {
            using var fsql = InstallDatabaseFactory.CreateProbe(spec.Provider,
                InstallConnectionString.BuildDatabaseConnectionString(spec, includeDatabase: true));
            var tables = InstallProbeSql.ToInt32(await fsql.Ado.ExecuteScalarAsync(
                InstallProbeSql.CountTables(spec.Provider, spec.Database), cancellationToken: cancellationToken));
            if (tables == 0)
            {
                return false;
            }

            var key = InstallProbeSql.SqlLiteral(MudAdmin.Seeding.InstallSeedData.InstallTimeKey);
            var markerSql = spec.IsOracle
                ? $"SELECT COUNT(1) FROM \"sys_config\" WHERE \"config_key\" = {key}"
                : $"SELECT COUNT(1) FROM sys_config WHERE config_key = {key}";
            var marker = InstallProbeSql.ToInt32(await fsql.Ado.ExecuteScalarAsync(markerSql,
                cancellationToken: cancellationToken));
            if (marker == 0)
            {
                return false;
            }

            var adminExists = await fsql.Select<SysUser>()
                .Where(user => user.UserId == SystemConstants.SuperAdminUserId)
                .AnyAsync(cancellationToken);
            var clientIds = MudAdmin.Seeding.InstallSeedData.Clients.Select(client => client.Id).ToArray();
            var clientsReady = await fsql.Select<SysClient>()
                .Where(client => clientIds.Contains(client.Id))
                .CountAsync(cancellationToken) == clientIds.Length;
            return adminExists && clientsReady;
        }
        catch
        {
            // 数据库不可用或尚未建表：视为未安装，交由向导处理
            return false;
        }
    }

    private IDatabaseProbe ResolveDatabaseProbe(string provider)
        => _databaseProbes.TryGetValue(provider, out var probe)
            ? probe
            : throw new ServiceException(
                "暂不支持该数据库类型，请选择 MySQL / SQL Server / PostgreSQL / Oracle / SQLite");

    private IVectorStoreProbe ResolveVectorProbe(string provider)
        => _vectorStoreProbes.TryGetValue(provider, out var probe)
            ? probe
            : throw new ServiceException("向量存储仅支持 BuiltIn、PgVector 或 Qdrant");

    /// <summary>扩展状态摘要（与 PgVector 探针同一口径）。</summary>
    internal static string FormatExtension(VectorExtensionInfo extension)
    {
        var text = extension.Detected
            ? $"vector 扩展已安装（{extension.Version}）"
            : extension.Available
                ? $"vector 扩展未安装，但该实例可提供 {extension.AvailableVersion}"
                : "vector 扩展未安装，且实例未提供可用版本";
        return $"{text}；目标库已有 vector 列 {extension.VectorColumnCount} 个";
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "数据库探测异常：{Provider} {Host}:{Port} 用户={UserName}")]
        public static partial void LogDatabaseFailed(ILogger logger, Exception exception, string provider,
            string host, int port, string userName);
    }
}
