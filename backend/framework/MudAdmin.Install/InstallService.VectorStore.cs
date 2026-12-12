using System.Globalization;
using System.Net.Http;
using System.Text;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Dtos.Install;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Infrastructure.Install;

/// <summary>
/// 向量存储（安装向导第 2 步，PRD-22）：选型规范化、目标库 pgvector 扩展检测与连通性探测。
/// <para>
/// 约束：只做只读检测与连通性校验，<b>绝不</b>执行 <c>CREATE EXTENSION</c> 等 DDL；
/// 扩展缺失时给出手动 SQL、权限前提与影响说明（决策 D2/D3）。
/// </para>
/// </summary>
public sealed partial class InstallService
{
    /// <summary>Qdrant 探测超时（与 PRD §3.2 一致）</summary>
    private const int VectorProbeHttpTimeoutSeconds = 30;

    /// <summary>
    /// 向量探测专用 HttpClient：安装期低频调用，固定超时；不经过 IHttpClientFactory（组合根不引用 Microsoft.Extensions.Http）。
    /// </summary>
    private static readonly HttpClient VectorProbeHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(VectorProbeHttpTimeoutSeconds)
    };

    /// <summary>向量存储配置（规范化后）；密钥字段只用于连接与落盘，不进日志与报告。</summary>
    internal sealed record VectorStoreSpec(string Provider, string PgVectorConnectionString, string QdrantEndpoint,
        string? QdrantApiKey);

    /// <summary>pgvector 扩展检测结论（只读查询目标库）。</summary>
    private sealed record VectorExtensionInfo(bool Detected, string? Version, bool Available, string? AvailableVersion,
        int VectorColumnCount);

    private sealed record VectorStoreProbeResult(bool Success, string Message, string? Detail, string? Advice,
        string Provider, bool ExtensionDetected, string? ExtensionVersion);

    /// <inheritdoc />
    public async Task<InstallVectorTestResultVo> TestVectorStoreAsync(InstallVectorTestBo? body, string? token,
        bool localRequest, CancellationToken cancellationToken = default)
    {
        DbSpec database;
        VectorStoreSpec vector;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var state = await LoadOrDetectAsync(cancellationToken);
            await RequireTokenAsync(state, token, localRequest, cancellationToken);
            database = body?.Database is not null
                ? NormalizeDatabase(body.Database)
                : ReadConfiguredConnection()?.Database
                  ?? throw new ServiceException("请先完成第 1 步的数据库配置，或改用部署配置中的连接");
            // 未显式提交向量配置时（托管部署 / 复用部署配置），直接校验部署文件中的现网设置，
            // 避免用向导默认值 BuiltIn 误测真实提供程序
            vector = body?.VectorStore is not null
                ? NormalizeVectorStore(body.VectorStore, database)
                : ReadConfiguredVectorStore(database);
        }
        finally
        {
            _gate.Release();
        }

        var probe = await ProbeVectorStoreAsync(database, vector, cancellationToken);
        if (probe.Success)
        {
            Log.LogVectorStoreProbePassed(_logger, probe.Provider, probe.Detail);
        }
        else
        {
            Log.LogVectorStoreProbeFailed(_logger, probe.Provider, probe.Message, probe.Advice);
            await AppendLogAsync(
                $"向量存储测试失败：{probe.Provider}；{probe.Message}；{probe.Advice}", cancellationToken);
        }

        return new InstallVectorTestResultVo(probe.Success, probe.Message, probe.Detail, probe.Advice,
            probe.Provider, probe.ExtensionDetected, probe.ExtensionVersion);
    }

    // ———————————————————— 规范化 ————————————————————

    /// <summary>
    /// 规范化向量存储配置。提供程序缺省 BuiltIn；PgVector 未填连接串时按系统主库派生（同库）；
    /// Qdrant 必须有合法的 http/https 绝对地址。非法取值抛业务异常，避免把错误配置写进部署文件。
    /// </summary>
    internal static VectorStoreSpec NormalizeVectorStore(InstallVectorStoreBo? request, DbSpec database)
    {
        var provider = NormalizeProvider(request?.Provider);
        if (string.Equals(provider, AiVectorStoreOptions.PgVector, StringComparison.Ordinal)
            && !string.Equals(database.Provider, "postgresql", StringComparison.OrdinalIgnoreCase))
        {
            throw new ServiceException($"PgVector 需要以 PostgreSQL 作为系统主库，当前主库为 {database.Provider}");
        }

        var pgConnection = NullIfWhiteSpace(request?.PgVectorConnectionString);
        if (string.Equals(provider, AiVectorStoreOptions.PgVector, StringComparison.Ordinal))
        {
            pgConnection = string.IsNullOrWhiteSpace(pgConnection)
                ? BuildDatabaseConnectionString(database, includeDatabase: true)
                : pgConnection;
        }
        else
        {
            pgConnection = string.Empty;
        }

        // 未选中 Qdrant 时不保留其地址与密钥：切回 BuiltIn/PgVector 后旧值既无用又属于敏感信息
        var endpoint = string.Empty;
        string? apiKey = null;
        if (string.Equals(provider, AiVectorStoreOptions.Qdrant, StringComparison.Ordinal))
        {
            endpoint = NullIfWhiteSpace(request?.QdrantEndpoint) ?? string.Empty;
            if (!IsValidHttpEndpoint(endpoint))
            {
                throw new ServiceException("请填写有效的 Qdrant 服务地址（http/https 绝对地址，不含用户信息与查询参数）");
            }

            apiKey = NullIfWhiteSpace(request?.QdrantApiKey);
            if (apiKey is not null && apiKey.Any(char.IsControl))
            {
                throw new ServiceException("Qdrant API Key 不能包含换行等控制字符");
            }
        }

        return new VectorStoreSpec(provider, pgConnection, endpoint, apiKey);
    }

    /// <summary>读取部署配置中的向量存储设置（托管部署/复用部署配置时展示与沿用）。</summary>
    private VectorStoreSpec ReadConfiguredVectorStore(DbSpec database)
    {
        var provider = NormalizeProvider(NullIfWhiteSpace(_configuration["Ai:VectorStore:Provider"]));
        var pgConnection = NullIfWhiteSpace(_configuration["Ai:VectorStore:PgVectorConnectionString"]);
        var endpoint = NullIfWhiteSpace(_configuration["Ai:VectorStore:QdrantEndpoint"]) ?? string.Empty;
        var apiKey = NullIfWhiteSpace(_configuration["Ai:VectorStore:QdrantApiKey"]);
        return NormalizeVectorStore(new InstallVectorStoreBo
        {
            Provider = provider,
            PgVectorConnectionString = pgConnection,
            QdrantEndpoint = endpoint,
            QdrantApiKey = apiKey
        }, database);
    }

    private static string NormalizeProvider(string? text)
    {
        var provider = NullIfWhiteSpace(text) ?? AiVectorStoreOptions.BuiltIn;
        if (string.Equals(provider, AiVectorStoreOptions.BuiltIn, StringComparison.OrdinalIgnoreCase))
        {
            return AiVectorStoreOptions.BuiltIn;
        }
        if (string.Equals(provider, AiVectorStoreOptions.PgVector, StringComparison.OrdinalIgnoreCase))
        {
            return AiVectorStoreOptions.PgVector;
        }
        if (string.Equals(provider, AiVectorStoreOptions.Qdrant, StringComparison.OrdinalIgnoreCase))
        {
            return AiVectorStoreOptions.Qdrant;
        }
        throw new ServiceException("向量存储仅支持 BuiltIn、PgVector 或 Qdrant");
    }

    private static bool IsValidHttpEndpoint(string endpoint)
        => Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
           && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
           && string.IsNullOrEmpty(uri.UserInfo)
           && string.IsNullOrEmpty(uri.Query)
           && string.IsNullOrEmpty(uri.Fragment);

    // ———————————————————— 生效语义 ————————————————————

    /// <summary>
    /// 向量配置是否相对运行期当前值有变化（必须在写文件与热加载之前取样）。
    /// 向量存储是启动期快照，任何差异都要求重启才生效（PRD-22 D9）。
    /// </summary>
    private bool VectorStoreChanged(VectorStoreSpec vector)
    {
        var currentProvider = NormalizeProvider(NullIfWhiteSpace(_configuration["Ai:VectorStore:Provider"]));
        if (!string.Equals(currentProvider, vector.Provider, StringComparison.Ordinal))
        {
            return true;
        }

        // 只比较当前提供程序真正消费的键：切换提供程序后残留的其他键不参与运行期，清理它们不需要重启
        if (string.Equals(vector.Provider, AiVectorStoreOptions.BuiltIn, StringComparison.Ordinal))
        {
            return false;
        }

        if (string.Equals(vector.Provider, AiVectorStoreOptions.PgVector, StringComparison.Ordinal))
        {
            return !SameConfigText(_configuration["Ai:VectorStore:PgVectorConnectionString"],
                vector.PgVectorConnectionString);
        }

        return !SameConfigText(_configuration["Ai:VectorStore:QdrantEndpoint"], vector.QdrantEndpoint)
               || !SameConfigText(_configuration["Ai:VectorStore:QdrantApiKey"], vector.QdrantApiKey ?? string.Empty);
    }

    /// <summary>
    /// 状态展示用的提供程序：已安装优先回显安装结果，否则回显部署配置中的当前值（只读展示场景，非法值忽略）。
    /// </summary>
    internal string? ResolveVectorStoreProviderForStatus()
    {
        var raw = NullIfWhiteSpace(_configuration["Ai:VectorStore:Provider"]);
        if (raw is null)
        {
            return null;
        }

        try
        {
            return NormalizeProvider(raw);
        }
        catch (ServiceException)
        {
            return null;
        }
    }

    private static bool SameConfigText(string? left, string? right)
        => string.Equals(NullIfWhiteSpace(left) ?? string.Empty, NullIfWhiteSpace(right) ?? string.Empty,
            StringComparison.Ordinal);

    /// <summary>重启提示分区文案：连接类与向量存储分开说明，并提示切换提供程序需重建索引（D9/D10）。</summary>
    internal static string BuildRestartHint(bool useCurrentConfig, bool reloadOk, bool vectorChanged, string provider)
    {
        if (!vectorChanged)
        {
            if (useCurrentConfig)
            {
                return "连接配置来自部署配置，无需重启，可直接使用管理员账号登录";
            }

            return reloadOk
                ? "运行配置已自动生效，无需重启，可直接使用管理员账号登录"
                : "连接配置已写入，但运行期热加载未通过自检，请重启服务后登录";
        }

        var connection = useCurrentConfig
            ? "连接配置来自部署配置，无需重启"
            : reloadOk
                ? "数据库与缓存连接已热加载生效"
                : "连接配置已写入但热加载未通过自检，需重启";
        return $"{connection}；向量存储已配置为 {provider}，该节属启动期快照，必须重启 Api 与 JobWorker 后才生效。" +
               "若更换了提供程序，旧向量目标将失效，需在知识库中重新建立索引。";
    }

    // ———————————————————— 探测 ————————————————————

    /// <summary>
    /// 向量存储探测总入口：BuiltIn 零依赖直接可用；PgVector 走目标库扩展检测 + 连接校验；
    /// Qdrant 走 HTTP 就绪探针。主库为 PostgreSQL 时顺带回报扩展状态，供向导展示徽标。
    /// </summary>
    private async Task<VectorStoreProbeResult> ProbeVectorStoreAsync(DbSpec database, VectorStoreSpec vector,
        CancellationToken cancellationToken)
    {
        var extension = string.Equals(database.Provider, "postgresql", StringComparison.OrdinalIgnoreCase)
            ? await DetectVectorExtensionAsync(BuildDatabaseConnectionString(database, includeDatabase: true),
                cancellationToken)
            : null;

        if (string.Equals(vector.Provider, AiVectorStoreOptions.BuiltIn, StringComparison.Ordinal))
        {
            var detail = extension is null
                ? "文本分段写入系统表（bytea），单库分段数上限取 Ai:VectorStore:BuiltInMaxChunks"
                : $"主库 {FormatExtension(extension)}；内置存储不依赖该扩展";
            return new VectorStoreProbeResult(true, "内置向量存储可用（零外部依赖）", detail, null,
                vector.Provider, extension?.Detected ?? false, extension?.Version);
        }

        var result = string.Equals(vector.Provider, AiVectorStoreOptions.PgVector, StringComparison.Ordinal)
            ? await ProbePgVectorAsync(vector, cancellationToken)
            : await ProbeQdrantAsync(vector, cancellationToken);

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

    /// <summary>PgVector：用独立临时连接校验连接串可用，并在目标库上检测扩展（不复用 DI）。</summary>
    private async Task<VectorStoreProbeResult> ProbePgVectorAsync(VectorStoreSpec vector,
        CancellationToken cancellationToken)
    {
        VectorExtensionInfo extension;
        using (var fsql = BuildProbeSql(vector.PgVectorConnectionString, "postgresql"))
        {
            try
            {
                await fsql.Ado.ExecuteScalarAsync("SELECT 1", cancellationToken: cancellationToken);
            }
            catch (Exception ex)
            {
                // 连接串可能带口令，只记录异常（驱动消息不含连接串）
                Log.LogVectorStorePgConnectFailed(_logger, ex);
                var (_, message, advice) = ClassifyDatabaseError(ex);
                return new VectorStoreProbeResult(false, message, null, advice, vector.Provider, false, null);
            }

            // 连接已可用，扩展检测单独兜底：系统目录查询失败属于"检测失败"，
            // 不能笼统报成"数据库连接失败"，否则会把人引向排查连接串。
            try
            {
                extension = await DetectVectorExtensionOnAsync(fsql, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.LogVectorStoreExtensionProbeFailed(_logger, ex);
                return new VectorStoreProbeResult(false, "vector 扩展检测失败", Truncate(ex.Message),
                    "数据库连接正常，但读取 pg_extension / pg_available_extensions 失败；" +
                    "请确认该账号可读取系统目录，或下载日志联系技术支持。", vector.Provider, false, null);
            }
        }

        if (!extension.Detected)
        {
            var available = extension.Available && extension.AvailableVersion is not null
                ? $"该实例已提供 vector {extension.AvailableVersion}，可直接安装。"
                : "该实例可能未安装 pgvector 软件包，请联系运维安装对应发行包。";
            return new VectorStoreProbeResult(false, "目标库尚未安装 vector 扩展", FormatExtension(extension),
                $"请在目标库手动执行：CREATE EXTENSION IF NOT EXISTS vector;（需超级用户，或 PostgreSQL 13+ 且扩展被标记 trusted 时由库属主执行）。" +
                $"也可在 template1 中预装，使新建库自带。安装向导不会代为安装。{available}",
                vector.Provider, false, null);
        }

        // HNSW 迭代扫描（大结果集检索稳定性）需 pgvector ≥ 0.8，低版本只提示不阻断
        var lowVersion = IsBelowIterativeScanVersion(extension.Version);
        var detail = $"{FormatExtension(extension)}；{(lowVersion ? "版本低于 0.8，HNSW 迭代扫描不可用，大数据量检索可能退化" : "HNSW 迭代扫描可用")}";
        return new VectorStoreProbeResult(true, $"PgVector 连接正常，vector {extension.Version} 已就绪", detail, null,
            vector.Provider, true, extension.Version);
    }

    /// <summary>Qdrant：<c>GET {endpoint}/readyz</c>，2xx 即视为就绪。</summary>
    private static async Task<VectorStoreProbeResult> ProbeQdrantAsync(VectorStoreSpec vector,
        CancellationToken cancellationToken)
    {
        var url = vector.QdrantEndpoint.TrimEnd('/') + "/readyz";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(VectorProbeHttpTimeoutSeconds));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrEmpty(vector.QdrantApiKey))
            {
                request.Headers.Add("api-key", vector.QdrantApiKey);
            }

            using var response = await VectorProbeHttpClient.SendAsync(request, timeout.Token);
            if (response.IsSuccessStatusCode)
            {
                return new VectorStoreProbeResult(true, "Qdrant 服务就绪",
                    $"GET {url} 返回 HTTP {(int)response.StatusCode}", null, vector.Provider, false, null);
            }

            var body = await SafeReadBodyAsync(response, cancellationToken);
            return new VectorStoreProbeResult(false, $"Qdrant 服务未就绪（HTTP {(int)response.StatusCode}）",
                Truncate(body),
                "请确认 Qdrant 已启动、服务地址正确；若使用 API Key，请核对密钥与访问策略。",
                vector.Provider, false, null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new VectorStoreProbeResult(false, "连接 Qdrant 超时", null,
                "请检查服务地址、网络与防火墙后重试。", vector.Provider, false, null);
        }
        catch (HttpRequestException ex)
        {
            return new VectorStoreProbeResult(false, "无法连接 Qdrant 服务", Truncate(ex.Message),
                "请确认服务地址是否为 http/https、端口是否放通，以及 Qdrant 是否已启动。",
                vector.Provider, false, null);
        }
        catch (Exception ex)
        {
            return new VectorStoreProbeResult(false, "Qdrant 连通性测试失败", Truncate(ex.Message),
                "请检查服务地址与网络后重试；若仍失败，请下载日志并联系技术支持。",
                vector.Provider, false, null);
        }
    }

    /// <summary>在目标库上检测 pgvector 扩展：是否已装、可装版本、已有 vector 列数量（全部只读）。</summary>
    private static async Task<VectorExtensionInfo> DetectVectorExtensionAsync(string connectionString,
        CancellationToken cancellationToken)
    {
        try
        {
            using var fsql = BuildProbeSql(connectionString, "postgresql");
            return await DetectVectorExtensionOnAsync(fsql, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 探测失败不算致命：调用方按“未知”处理，PgVector 分支会用自身连接再判定一次
            return new VectorExtensionInfo(false, null, false, null, 0);
        }
    }

    private static async Task<VectorExtensionInfo> DetectVectorExtensionOnAsync(IFreeSql fsql,
        CancellationToken cancellationToken)
    {
        var version = Convert.ToString(await fsql.Ado.ExecuteScalarAsync(
            "SELECT extversion FROM pg_extension WHERE extname = 'vector'", cancellationToken: cancellationToken),
            CultureInfo.InvariantCulture);
        var detected = !string.IsNullOrWhiteSpace(version);

        // pg_available_extensions 的列是 name/default_version/installed_version/comment，没有 version 列
        var availableVersion = Convert.ToString(await fsql.Ado.ExecuteScalarAsync(
            "SELECT default_version FROM pg_available_extensions WHERE name = 'vector'", cancellationToken: cancellationToken),
            CultureInfo.InvariantCulture);
        var available = !string.IsNullOrWhiteSpace(availableVersion);

        var columns = Convert.ToInt32(await fsql.Ado.ExecuteScalarAsync(
            "SELECT COUNT(1) FROM information_schema.columns WHERE udt_name = 'vector'",
            cancellationToken: cancellationToken), CultureInfo.InvariantCulture);

        return new VectorExtensionInfo(detected, detected ? version : null, available,
            available ? availableVersion : null, columns);
    }

    /// <summary>扩展状态摘要（面向用户的中文描述，不含连接信息）。</summary>
    private static string FormatExtension(VectorExtensionInfo extension)
    {
        var text = extension.Detected
            ? $"vector 扩展已安装（{extension.Version}）"
            : extension.Available
                ? $"vector 扩展未安装，但该实例可提供 {extension.AvailableVersion}"
                : "vector 扩展未安装，且实例未提供可用版本";
        return $"{text}；目标库已有 vector 列 {extension.VectorColumnCount} 个";
    }

    /// <summary>pgvector &lt; 0.8 不支持 HNSW 迭代扫描（大结果集检索稳定性）。</summary>
    private static bool IsBelowIterativeScanVersion(string? version)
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

    private static async Task<string> SafeReadBodyAsync(HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadAsStringAsync(cancellationToken);
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private static string Truncate(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return "上游未返回错误信息";
        }

        var text = message.Trim().ReplaceLineEndings(" ");
        return text.Length <= 200 ? text : text[..200] + "…";
    }

    /// <summary>本分部日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "安装向导向量存储测试通过：{Provider}（{Detail}）")]
        public static partial void LogVectorStoreProbePassed(ILogger logger, string provider, string? detail);

        [LoggerMessage(Level = LogLevel.Warning, Message = "安装向导向量存储测试失败：{Provider}，原因={Message}，建议={Advice}")]
        public static partial void LogVectorStoreProbeFailed(ILogger logger, string provider, string message,
            string? advice);

        [LoggerMessage(Level = LogLevel.Warning, Message = "PgVector 目标库连接失败（不记录连接串）")]
        public static partial void LogVectorStorePgConnectFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "PgVector 扩展检测失败（连接已通过，系统目录查询出错）")]
        public static partial void LogVectorStoreExtensionProbeFailed(ILogger logger, Exception exception);
    }
}
