using System.Data.Common;
using System.Globalization;
using System.Net;
using System.Text;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Dtos.Install;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Utils;
using StackExchange.Redis;

namespace MudAdmin.Install;

/// <summary>
/// 安装配置的规范化与部署配置读取：向导请求 / 当前配置 / 安装文件 → <see cref="InstallSpec"/>。
/// 只做校验、解析与纯构造，不发起 IO 探测（探测在 <see cref="InstallProbeService"/>）。
/// </summary>
public sealed class InstallSpecNormalizer(IOptions<InstallOptions> options, IConfiguration configuration)
{
    /// <summary>规范化向导填写的完整安装配置。</summary>
    public static InstallSpec NormalizeSpec(InstallExecuteBo request)
    {
        var database = InstallRequestMapper.NormalizeDatabase(request.Database);
        return new InstallSpec(database, NormalizeVectorStore(request.VectorStore, database),
            InstallRequestMapper.NormalizeRedis(request.Redis), InstallRequestMapper.NormalizeAdmin(request.Admin), request.DemoData);
    }

    /// <summary>
    /// 使用部署配置中的连接执行安装（托管部署，或运维已手工填写连接串的场景），管理员仍由用户填写。
    /// </summary>
    public InstallSpec BuildConfiguredSpec(InstallAdminBo? admin, bool demoData)
    {
        var configured = ReadConfiguredConnection();
        if (configured is null)
        {
            throw new ServiceException("当前部署未同时提供数据库与缓存连接配置，请在向导中填写连接信息，或联系运维检查部署环境");
        }

        return new InstallSpec(configured.Database, ReadConfiguredVectorStore(configured.Database),
            configured.Redis, InstallRequestMapper.NormalizeAdmin(admin), demoData);
    }

    /// <summary>
    /// 读取部署配置中已有的数据库与缓存连接（appsettings.json / appsettings.Install.json / 环境变量）。
    /// 缺失或不完整时返回 null，由用户在向导中手工填写。
    /// </summary>
    public ConfiguredConnection? ReadConfiguredConnection()
    {
        var connectionString = configuration["FreeSql:ConnectionString"];
        var redisConfiguration = configuration["Redis:Configuration"];
        var redisDatabaseText = configuration["Redis:Database"];
        var provider = configuration["FreeSql:Provider"];

        // 安全网：热加载失败（RequiresRestart=true）时进程内的 IConfiguration 仍是旧快照，
        // 此时若只看配置会把"已写入新连接但未生效"误判成"连接配置缺失"，进而把已安装状态打回安装向导。
        // 因此配置里读不到时回读安装文件确认实际内容（热加载成功后本分支不会命中）。
        if (string.IsNullOrWhiteSpace(connectionString) || string.IsNullOrWhiteSpace(redisConfiguration))
        {
            var fromFile = ReadInstallFileConfiguration();
            if (fromFile is not null)
            {
                connectionString = NullIfWhiteSpace(connectionString) ?? fromFile["FreeSql:ConnectionString"];
                redisConfiguration = NullIfWhiteSpace(redisConfiguration) ?? fromFile["Redis:Configuration"];
                redisDatabaseText = NullIfWhiteSpace(redisDatabaseText) ?? fromFile["Redis:Database"];
                provider ??= fromFile["FreeSql:Provider"];
            }
        }

        if (string.IsNullOrWhiteSpace(connectionString) || string.IsNullOrWhiteSpace(redisConfiguration))
        {
            return null;
        }

        // Redis 库号只认 Redis:Database（默认 0），连接串里的 defaultDatabase 不参与运行期目标。
        var redisDatabase = 0;
        if (!string.IsNullOrWhiteSpace(redisDatabaseText)
            && (!int.TryParse(redisDatabaseText, NumberStyles.Integer, CultureInfo.InvariantCulture,
                    out redisDatabase)
                || redisDatabase < 0))
        {
            return null;
        }

        try
        {
            return new ConfiguredConnection(
                InstallRequestMapper.ParseDatabaseConnectionString(connectionString, provider),
                InstallRequestMapper.ParseRedisConfiguration(redisConfiguration, redisDatabase));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>回读安装向导写入的配置文件；文件不存在或非法时返回 null。</summary>
    private IConfiguration? ReadInstallFileConfiguration()
    {
        var path = options.Value.ConfigFile;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            return new ConfigurationBuilder()
                .AddJsonFile(path, optional: true, reloadOnChange: false)
                .Build();
        }
        catch
        {
            return null;
        }
    }

    internal static string? NullIfWhiteSpace(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>规范化向量存储配置：提供程序缺省 BuiltIn；PgVector 连接串按主库派生；Qdrant 校验地址。</summary>
    public static VectorStoreSpec NormalizeVectorStore(InstallVectorStoreBo? request, DbSpec database)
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
                ? InstallConnectionString.BuildDatabaseConnectionString(database, includeDatabase: true)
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
    public VectorStoreSpec ReadConfiguredVectorStore(DbSpec database)
    {
        var provider = NullIfWhiteSpace(configuration["Ai:VectorStore:Provider"]);
        var pgConnection = NullIfWhiteSpace(configuration["Ai:VectorStore:PgVectorConnectionString"]);
        var endpoint = NullIfWhiteSpace(configuration["Ai:VectorStore:QdrantEndpoint"]) ?? string.Empty;
        var apiKey = NullIfWhiteSpace(configuration["Ai:VectorStore:QdrantApiKey"]);
        return NormalizeVectorStore(new InstallVectorStoreBo
        {
            Provider = provider,
            PgVectorConnectionString = pgConnection,
            QdrantEndpoint = endpoint,
            QdrantApiKey = apiKey
        }, database);
    }

    internal static string NormalizeProvider(string? text)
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

    internal static bool IsValidHttpEndpoint(string endpoint)
        => Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
           && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
           && string.IsNullOrEmpty(uri.UserInfo)
           && string.IsNullOrEmpty(uri.Query)
           && string.IsNullOrEmpty(uri.Fragment);

    /// <summary>
    /// 向量配置是否相对运行期当前值有变化（必须在写文件与热加载之前取样）。
    /// 向量存储是启动期快照，任何差异都要求重启才生效。
    /// </summary>
    public bool VectorStoreChanged(VectorStoreSpec vector)
    {
        var currentProvider = NormalizeProvider(NullIfWhiteSpace(configuration["Ai:VectorStore:Provider"]));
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
            return !SameConfigText(configuration["Ai:VectorStore:PgVectorConnectionString"],
                vector.PgVectorConnectionString);
        }

        return !SameConfigText(configuration["Ai:VectorStore:QdrantEndpoint"], vector.QdrantEndpoint)
               || !SameConfigText(configuration["Ai:VectorStore:QdrantApiKey"], vector.QdrantApiKey ?? string.Empty);
    }

    /// <summary>
    /// 状态展示用的提供程序：优先回显部署配置中的当前值（只读展示场景，非法值忽略）。
    /// </summary>
    public string? ResolveVectorStoreProviderForStatus()
    {
        var raw = NullIfWhiteSpace(configuration["Ai:VectorStore:Provider"]);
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

    internal static bool SameConfigText(string? left, string? right)
        => string.Equals(NullIfWhiteSpace(left) ?? string.Empty, NullIfWhiteSpace(right) ?? string.Empty,
            StringComparison.Ordinal);

}
