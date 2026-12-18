using System.Globalization;

using Microsoft.Extensions.Logging;

using MudAdmin.Persistence.FreeSql.Install;

namespace MudAdmin.Install;

/// <summary>
/// PgVector 探测：用独立临时连接校验连接串可用，并在目标库上检测扩展（不复用 DI）。
/// 只做只读检测与连通性校验，绝不执行 CREATE EXTENSION。
/// </summary>
public sealed partial class PgVectorProbe(ILogger<PgVectorProbe> logger) : IVectorStoreProbe
{
    /// <inheritdoc />
    public string Provider => AiVectorStoreOptions.PgVector;

    /// <inheritdoc />
    public async Task<VectorExtensionInfo?> DetectExtensionAsync(DbSpec database, CancellationToken cancellationToken)
        => await DetectVectorExtensionOnAsync(
            InstallConnectionString.BuildDatabaseConnectionString(database, includeDatabase: true), cancellationToken);

    /// <inheritdoc />
    public async Task<VectorStoreProbeResult> ProbeAsync(VectorStoreSpec vectorStore,
        CancellationToken cancellationToken)
    {
        VectorExtensionInfo extension;
        using (var fsql = InstallDatabaseFactory.CreateProbe("postgresql", vectorStore.PgVectorConnectionString))
        {
            try
            {
                await fsql.Ado.ExecuteScalarAsync("SELECT 1", cancellationToken: cancellationToken);
            }
            catch (Exception ex)
            {
                // 连接串可能带口令，只记录异常（驱动消息不含连接串）
                Log.LogConnectFailed(logger, ex);
                var (_, message, advice) = InstallProbeErrorDescriber.ClassifyDatabaseError(ex);
                return new VectorStoreProbeResult(false, message, null, advice, vectorStore.Provider, false, null);
            }

            // 连接已可用，扩展检测单独兜底：系统目录查询失败属于"检测失败"，
            // 不能笼统报成"数据库连接失败"，否则会把人引向排查连接串。
            try
            {
                extension = await DetectVectorExtensionOnAsync(fsql, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogExtensionProbeFailed(logger, ex);
                return new VectorStoreProbeResult(false, "vector 扩展检测失败", Truncate(ex.Message),
                    "数据库连接正常，但读取 pg_extension / pg_available_extensions 失败；" +
                    "请确认该账号可读取系统目录，或下载日志联系技术支持。", vectorStore.Provider, false, null);
            }
        }

        if (!extension.Detected)
        {
            var available = extension.Available && extension.AvailableVersion is not null
                ? $"该实例已提供 vector {extension.AvailableVersion}，可直接安装。"
                : "该实例可能未安装 pgvector 软件包，请联系运维安装对应发行包。";
            return new VectorStoreProbeResult(false, "目标库尚未安装 vector 扩展",
                InstallProbeService.FormatExtension(extension),
                $"请在目标库手动执行：CREATE EXTENSION IF NOT EXISTS vector;（需超级用户，或 PostgreSQL 13+ 且扩展被标记 trusted 时由库属主执行）。" +
                $"也可在 template1 中预装，使新建库自带。安装向导不会代为安装。{available}",
                vectorStore.Provider, false, null);
        }

        // HNSW 迭代扫描（大结果集检索稳定性）需 pgvector ≥ 0.8，低版本只提示不阻断
        var lowVersion = IsBelowIterativeScanVersion(extension.Version);
        var detail = $"{InstallProbeService.FormatExtension(extension)}；{(lowVersion ? "版本低于 0.8，HNSW 迭代扫描不可用，大数据量检索可能退化" : "HNSW 迭代扫描可用")}";
        return new VectorStoreProbeResult(true, $"PgVector 连接正常，vector {extension.Version} 已就绪", detail, null,
            vectorStore.Provider, true, extension.Version);
    }

    /// <summary>在给定连接串上检测 pgvector 扩展：是否已装、可装版本、已有 vector 列数量（全部只读）。</summary>
    internal static async Task<VectorExtensionInfo> DetectVectorExtensionOnAsync(string connectionString,
        CancellationToken cancellationToken)
    {
        try
        {
            using var fsql = InstallDatabaseFactory.CreateProbe("postgresql", connectionString);
            return await DetectVectorExtensionOnAsync(fsql, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 探测失败不算致命：按“未安装且实例未提供可用版本”回报，文案与旧实现保持一致
            return new VectorExtensionInfo(false, null, false, null, 0);
        }
    }

    private static async Task<VectorExtensionInfo> DetectVectorExtensionOnAsync(IFreeSql fsql,
        CancellationToken cancellationToken)
    {
        var version = InstallProbeSql.ToText(await fsql.Ado.ExecuteScalarAsync(
            "SELECT extversion FROM pg_extension WHERE extname = 'vector'", cancellationToken: cancellationToken));
        var detected = !string.IsNullOrWhiteSpace(version);

        // pg_available_extensions 的列是 name/default_version/installed_version/comment，没有 version 列
        var availableVersion = InstallProbeSql.ToText(await fsql.Ado.ExecuteScalarAsync(
            "SELECT default_version FROM pg_available_extensions WHERE name = 'vector'",
            cancellationToken: cancellationToken));
        var available = !string.IsNullOrWhiteSpace(availableVersion);

        var columns = InstallProbeSql.ToInt32(await fsql.Ado.ExecuteScalarAsync(
            "SELECT COUNT(1) FROM information_schema.columns WHERE udt_name = 'vector'",
            cancellationToken: cancellationToken));

        return new VectorExtensionInfo(detected, detected ? version : null, available,
            available ? availableVersion : null, columns);
    }

    /// <summary>pgvector &lt; 0.8 不支持 HNSW 迭代扫描（大结果集检索稳定性）。</summary>
    internal static bool IsBelowIterativeScanVersion(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return false;
        }

        var parts = version.Split('.');
        if (parts.Length < 2
            || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var major)
            || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var minor))
        {
            return false;
        }

        return major == 0 && minor < 8;
    }

    internal static string Truncate(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "上游未返回错误信息";
        }

        var text = message.Trim().ReplaceLineEndings(" ");
        return text.Length <= 200 ? text : text[..200] + "…";
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "PgVector 目标库连接失败（不记录连接串）")]
        public static partial void LogConnectFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "PgVector 扩展检测失败（连接已通过，系统目录查询出错）")]
        public static partial void LogExtensionProbeFailed(ILogger logger, Exception exception);
    }
}
