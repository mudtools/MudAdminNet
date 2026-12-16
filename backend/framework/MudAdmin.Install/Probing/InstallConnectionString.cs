using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace MudAdmin.Install;

/// <summary>
/// 安装期连接串与配置串的纯构造/解析（无 IO、无状态）：
/// 连接串直接拼接，因此主机/账号/库名必须先过正则白名单（见 InstallSpecNormalizer），
/// 密码统一走 <see cref="QuoteConnectionValue"/> 转义。
/// </summary>
public static partial class InstallConnectionString
{
    /// <summary>按方言拼出 FreeSql 可识别的连接串；SQLite 的 Database 即文件绝对路径。</summary>
    public static string BuildDatabaseConnectionString(DbSpec database, bool includeDatabase)
    {
        if (database.IsSqlite)
        {
            return $"Data Source={database.Database};";
        }

        var builder = new StringBuilder();
        switch (database.Provider)
        {
            case "sqlserver":
                builder.Append("Data Source=").Append(database.Host).Append(',').Append(database.Port).Append(';');
                if (includeDatabase)
                {
                    builder.Append("Initial Catalog=").Append(database.Database).Append(';');
                }

                builder.Append("User ID=").Append(database.UserName).Append(';');
                builder.Append("Password=").Append(QuoteConnectionValue(database.Password)).Append(';');
                builder.Append("TrustServerCertificate=True;Encrypt=False;Connection Timeout=10;");
                break;

            case "postgresql":
                builder.Append("Host=").Append(database.Host).Append(';');
                builder.Append("Port=").Append(database.Port).Append(';');
                // 未指定目标库时连接维护库 postgres，用于建库/存在性校验
                builder.Append("Database=").Append(includeDatabase ? database.Database : "postgres").Append(';');
                builder.Append("Username=").Append(database.UserName).Append(';');
                builder.Append("Password=").Append(QuoteConnectionValue(database.Password)).Append(';');
                builder.Append("Timeout=10;");
                break;

            case "oracle":
                // ODP.NET EZConnect：Data Source=host:port/service
                builder.Append("Data Source=").Append(database.Host).Append(':').Append(database.Port)
                    .Append('/').Append(database.Database).Append(';');
                builder.Append("User Id=").Append(database.UserName).Append(';');
                builder.Append("Password=").Append(QuoteConnectionValue(database.Password)).Append(';');
                builder.Append("Connection Timeout=10;");
                break;

            default:
                builder.Append("Server=").Append(database.Host).Append(';');
                builder.Append("Port=").Append(database.Port).Append(';');
                builder.Append("Uid=").Append(database.UserName).Append(';');
                builder.Append("Pwd=").Append(QuoteConnectionValue(database.Password)).Append(';');
                builder.Append("SslMode=None;AllowPublicKeyRetrieval=True;Connection Timeout=10;Charset=utf8mb4;");
                if (includeDatabase)
                {
                    builder.Append("Database=").Append(database.Database).Append(';');
                }

                break;
        }

        return builder.ToString();
    }

    /// <summary>连接串密码转义：含分隔符/引号/空白时用双引号包裹并翻倍内部引号。</summary>
    public static string QuoteConnectionValue(string value)
        => value.Any(c => c is ';' or '"' or '\'' || char.IsWhiteSpace(c))
            ? $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\""
            : value;

    /// <summary>主机/用户名禁止字符，避免连接串参数注入。</summary>
    public static bool ContainsUnsafeConnectionChar(string value)
        => value.Any(c => c is ';' or '=' or ',' or '\'' or '"' || char.IsWhiteSpace(c) || char.IsControl(c));

    /// <summary>缓存连接串（与运行期同一格式，不支持转义）。</summary>
    public static string BuildRedisConfiguration(RedisSpec redis)
    {
        var builder = new StringBuilder();
        builder.Append(redis.Host).Append(':').Append(redis.Port);
        if (!string.IsNullOrEmpty(redis.Password))
        {
            if (!InstallRequestMapper.IsRedisPasswordRepresentable(redis.Password))
            {
                throw new ServiceException("缓存密码不能包含逗号、双引号或首尾空格（缓存连接串不支持转义）");
            }

            builder.Append(",password=").Append(redis.Password);
        }

        // 库号只经 Redis:Database 表达（安装写入同批的 "database" 键），连接串不再重复 defaultDatabase
        builder.Append(",abortConnect=false");
        return builder.ToString();
    }

    /// <summary>IPv6 端点回写为 [地址]，与连接串写法一致。</summary>
    public static string FormatIpHost(IPEndPoint endpoint)
        => endpoint.AddressFamily == AddressFamily.InterNetworkV6
            ? $"[{endpoint.Address}]"
            : endpoint.Address.ToString();

    /// <summary>Redis 连接串中的 IPv6 端点解析（与运行期使用同一 ConfigurationOptions 解析器）。</summary>
    internal static (string Host, int Port) ResolveRedisEndpoint(System.Net.EndPoint endpoint)
        => endpoint switch
        {
            DnsEndPoint dns => (dns.Host, dns.Port),
            IPEndPoint ip => (FormatIpHost(ip), ip.Port),
            _ => throw new ServiceException("当前部署的缓存连接配置不完整，请联系运维检查部署环境")
        };

    internal static string ToInvariantString(object? value)
        => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
}
