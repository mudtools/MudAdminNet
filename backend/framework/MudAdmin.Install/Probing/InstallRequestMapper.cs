using System.Data.Common;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

using MudAdmin.Api.Contracts.Dtos.Install;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Utils;

using StackExchange.Redis;

namespace MudAdmin.Install;

/// <summary>
/// 向导请求 → 安装配置的纯归一化：连接串解析、方言默认值与输入校验。
/// 部署配置读取与向量选型在 <see cref="InstallSpecNormalizer"/>，探测在 <see cref="InstallProbeService"/>。
/// </summary>
public static partial class InstallRequestMapper
{
    internal static DbSpec ParseDatabaseConnectionString(string connectionString, string? provider)
    {
        var normalizedProvider = string.IsNullOrWhiteSpace(provider) ? "mysql" : provider.Trim().ToLowerInvariant();
        // 交给通用连接串解析器处理引号、转义与值内分隔符，避免含 ; 或 = 的口令被截断。
        var builder = new DbConnectionStringBuilder { ConnectionString = connectionString };
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string key in builder.Keys)
        {
            values[key] = Convert.ToString(builder[key], CultureInfo.InvariantCulture) ?? string.Empty;
        }

        string Get(params string[] keys)
        {
            foreach (var key in keys)
            {
                if (values.TryGetValue(key, out var value))
                {
                    return value;
                }
            }
            return string.Empty;
        }

        if (normalizedProvider == "sqlite")
        {
            var path = Get("Data Source", "DataSource", "Filename");
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ServiceException("当前部署的数据库连接配置不完整，请联系运维检查部署环境");
            }
            // 连接串已由运维填写，视为用户意图：文件/库不存在时由安装步骤创建（Oracle 除外）
            return new DbSpec("sqlite", string.Empty, 0, path, string.Empty, string.Empty, AutoCreate: true);
        }

        if (normalizedProvider == "oracle")
        {
            // ODP.NET 连接串：Data Source=host:port/service
            var dataSource = Get("Data Source", "DataSource").Trim();
            var service = string.Empty;
            var oracleHost = dataSource;
            var oraclePort = 1521;
            var slash = dataSource.IndexOf('/');
            if (slash > 0)
            {
                service = dataSource[(slash + 1)..];
                oracleHost = dataSource[..slash];
            }
            var oracleColon = oracleHost.LastIndexOf(':');
            if (oracleColon > 0 && int.TryParse(oracleHost[(oracleColon + 1)..], out var parsedOraclePort))
            {
                oracleHost = oracleHost[..oracleColon];
                oraclePort = parsedOraclePort;
            }
            var oracleUser = Get("User Id", "Uid", "User").Trim();
            if (string.IsNullOrWhiteSpace(oracleHost) || string.IsNullOrWhiteSpace(service))
            {
                throw new ServiceException("当前部署的数据库连接配置不完整，请联系运维检查部署环境");
            }
            return new DbSpec("oracle", oracleHost, oraclePort, service, oracleUser, Get("Password", "Pwd"),
                AutoCreate: false);
        }

        var host = (normalizedProvider == "postgresql"
            ? Get("Host", "Server", "Data Source")
            : Get("Server", "Data Source", "Host")).Trim();
        var database = Get("Database", "Initial Catalog").Trim();
        var userName = (normalizedProvider == "postgresql"
            ? Get("Username", "User ID", "Uid", "User")
            : Get("Uid", "User ID", "User", "Username")).Trim();
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(database) || string.IsNullOrWhiteSpace(userName))
        {
            throw new ServiceException("当前部署的数据库连接配置不完整，请联系运维检查部署环境");
        }

        var portText = Get("Port").Trim();
        var port = int.TryParse(portText, out var parsedPort) ? parsedPort : DefaultPort(normalizedProvider);
        // 兼容 Server=host:port 与 SQL Server 的 Data Source=host,port 写法（避免误拆 IPv6）
        var separator = host.Count(c => c == ':') == 1 ? ':' : host.Count(c => c == ',') == 1 ? ',' : '\0';
        if (string.IsNullOrWhiteSpace(portText) && separator != '\0')
        {
            var index = host.LastIndexOf(separator);
            if (index > 0 && int.TryParse(host[(index + 1)..], out var inlinePort))
            {
                host = host[..index];
                port = inlinePort;
            }
        }
        // 连接串由运维填写，允许安装步骤在目标库不存在时自动创建（Oracle 不支持建库）
        return new DbSpec(normalizedProvider, host, port, database, userName, Get("Pwd", "Password"), AutoCreate: true);
    }

    internal static RedisSpec ParseRedisConfiguration(string configuration, int database)
    {
        // 与运行期使用同一解析器；该格式不支持转义，含逗号/双引号/首尾空格的口令无法无损表达。
        var options = ConfigurationOptions.Parse(configuration);
        var endpoint = options.EndPoints.FirstOrDefault()
            ?? throw new ServiceException("当前部署的缓存连接配置不完整，请联系运维检查部署环境");
        var (host, port) = endpoint switch
        {
            DnsEndPoint dns => (dns.Host, dns.Port),
            IPEndPoint ip => (FormatIpHost(ip), ip.Port),
            _ => throw new ServiceException("当前部署的缓存连接配置不完整，请联系运维检查部署环境")
        };
        var password = string.IsNullOrEmpty(options.Password) ? null : options.Password;
        return new RedisSpec(host, port, password, database);
    }

    private static string FormatIpHost(IPEndPoint endpoint)
        => endpoint.AddressFamily == AddressFamily.InterNetworkV6
            ? $"[{endpoint.Address}]"
            : endpoint.Address.ToString();

    internal static DbSpec NormalizeDatabase(InstallDatabaseBo? request)
    {
        if (request is null)
        {
            throw new ServiceException("请填写数据库连接信息");
        }

        var provider = string.IsNullOrWhiteSpace(request.Provider) ? "mysql" : request.Provider.Trim().ToLowerInvariant();
        if (provider is not ("mysql" or "sqlserver" or "postgresql" or "oracle" or "sqlite"))
        {
            throw new ServiceException("暂不支持该数据库类型，请选择 MySQL / SQL Server / PostgreSQL / Oracle / SQLite");
        }

        if (provider == "oracle" && request.AutoCreateDatabase)
        {
            throw new ServiceException("Oracle 不支持自动创建数据库或用户，请提前创建 Schema 并关闭自动创建");
        }

        if (provider == "sqlite")
        {
            var filePath = request.Database?.Trim();
            if (string.IsNullOrWhiteSpace(filePath))
            {
                throw new ServiceException("请填写数据库文件路径");
            }
            if (filePath.IndexOfAny([';', '\'', '"', '\r', '\n', '\0']) >= 0)
            {
                throw new ServiceException("数据库文件路径包含不允许的字符");
            }
            if (!Path.IsPathRooted(filePath))
            {
                throw new ServiceException("数据库文件路径需要使用绝对路径");
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(filePath);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                throw new ServiceException("数据库文件路径格式不正确");
            }

            return new DbSpec("sqlite", string.Empty, 0, fullPath, string.Empty, string.Empty, request.AutoCreateDatabase);
        }

        var host = request.Host?.Trim();
        if (string.IsNullOrWhiteSpace(host))
        {
            throw new ServiceException("请填写数据库主机地址");
        }
        if (!ValidationPatterns.Host().IsMatch(host))
        {
            throw new ServiceException("数据库主机地址格式不正确，请填写 IP 或域名");
        }

        var port = request.Port ?? DefaultPort(provider);
        if (port is < 1 or > 65535)
        {
            throw new ServiceException("数据库端口必须在 1-65535 之间");
        }

        var database = request.Database?.Trim();
        if (!ValidateDatabaseName(provider, database, out var databaseMessage))
        {
            throw new ServiceException(databaseMessage);
        }

        var userName = request.UserName?.Trim();
        if (string.IsNullOrWhiteSpace(userName))
        {
            throw new ServiceException("请填写数据库用户名");
        }
        if (InstallConnectionString.ContainsUnsafeConnectionChar(userName))
        {
            throw new ServiceException("数据库用户名包含不允许的字符");
        }

        var password = request.Password ?? string.Empty;
        if (password.Any(char.IsControl))
        {
            throw new ServiceException("数据库密码不能包含换行等控制字符");
        }

        return new DbSpec(provider, host, port, database!, userName, password, request.AutoCreateDatabase);
    }

    internal static int DefaultPort(string provider) => provider switch
    {
        "sqlserver" => 1433,
        "postgresql" => 5432,
        "oracle" => 1521,
        _ => 3306
    };

    /// <summary>按数据库类型校验库名/服务名，避免把不安全字符拼进 DDL。</summary>
    internal static bool ValidateDatabaseName(string provider, string? database, out string message)
    {
        if (string.IsNullOrWhiteSpace(database))
        {
            message = "请填写数据库名";
            return false;
        }

        var (regex, hint) = provider switch
        {
            "sqlserver" => (ValidationPatterns.SqlServerDatabaseName(), "数据库名只能包含字母、数字、下划线、短横线或 $"),
            "postgresql" => (ValidationPatterns.PostgreSqlDatabaseName(), "PostgreSQL 数据库名需以小写字母或下划线开头，只能包含小写字母、数字和下划线"),
            "oracle" => (ValidationPatterns.OracleDatabaseName(), "Oracle 服务名/Schema 需以字母开头，只能包含字母、数字、_、$、#，最长 30 位"),
            _ => (ValidationPatterns.MySqlDatabaseName(), "数据库名只能包含字母、数字、下划线或短横线")
        };
        message = hint;
        return regex.IsMatch(database);
    }

    internal static RedisSpec NormalizeRedis(InstallRedisBo? request)
    {
        if (request is null)
        {
            throw new ServiceException("请填写缓存连接信息");
        }

        var host = request.Host?.Trim();
        if (string.IsNullOrWhiteSpace(host))
        {
            throw new ServiceException("请填写缓存主机地址");
        }
        if (!ValidationPatterns.Host().IsMatch(host))
        {
            throw new ServiceException("缓存主机地址格式不正确，请填写 IP 或域名");
        }

        var port = request.Port ?? 6379;
        if (port is < 1 or > 65535)
        {
            throw new ServiceException("缓存端口必须在 1-65535 之间");
        }

        var database = request.Database ?? 0;
        if (database is < 0 or > 15)
        {
            throw new ServiceException("缓存数据库序号必须在 0-15 之间");
        }

        var password = string.IsNullOrEmpty(request.Password) ? null : request.Password;
        if (password is not null && password.Any(char.IsControl))
        {
            throw new ServiceException("缓存密码不能包含换行等控制字符");
        }
        if (password is not null && !IsRedisPasswordRepresentable(password))
        {
            throw new ServiceException("缓存密码不能包含逗号、双引号或首尾空格（缓存连接串不支持转义）");
        }

        return new RedisSpec(host, port, password, database);
    }

    /// <summary>StackExchange.Redis 连接串按逗号分隔且不识别引号转义，这些字符无法无损写入。</summary>
    internal static bool IsRedisPasswordRepresentable(string password)
        => password.IndexOfAny([',', '"']) < 0
           && string.Equals(password, password.Trim(), StringComparison.Ordinal);

    internal static AdminSpec NormalizeAdmin(InstallAdminBo? request)
    {
        if (request is null)
        {
            throw new ServiceException("请填写管理员账号信息");
        }

        var userName = request.UserName?.Trim();
        if (string.IsNullOrWhiteSpace(userName) || !ValidationPatterns.UserName().IsMatch(userName))
        {
            throw new ServiceException("管理员用户名需 4-30 位，以字母开头，只能包含字母、数字和下划线");
        }

        var nickName = request.NickName?.Trim();
        if (string.IsNullOrWhiteSpace(nickName))
        {
            nickName = "系统管理员";
        }
        if (nickName.Length > 30)
        {
            throw new ServiceException("管理员昵称不能超过 30 个字符");
        }

        var password = request.Password ?? string.Empty;
        if (password.Length is < 8 or > 30)
        {
            throw new ServiceException("管理员密码需 8-30 位");
        }
        if (!password.Any(char.IsLetter) || !password.Any(char.IsDigit))
        {
            throw new ServiceException("管理员密码必须同时包含字母和数字");
        }
        if (string.Equals(password, userName, StringComparison.OrdinalIgnoreCase))
        {
            throw new ServiceException("管理员密码不能与用户名相同");
        }

        var email = request.Email?.Trim();
        if (!string.IsNullOrEmpty(email) && (email.Length > 50 || !ValidationPatterns.Email().IsMatch(email)))
        {
            throw new ServiceException("管理员邮箱格式不正确");
        }

        return new AdminSpec(userName!, nickName, password, string.IsNullOrEmpty(email) ? null : email);
    }

    internal static void ValidateAdmin(AdminSpec admin)
    {
        if (admin.UserName.Length is < 4 or > 30)
        {
            throw new InstallStepException("validation", "管理员用户名不符合要求", "请返回管理员步骤修改用户名。");
        }
        if (admin.Password.Length is < 8 or > 30)
        {
            throw new InstallStepException("validation", "管理员密码不符合要求", "请返回管理员步骤修改密码。");
        }
    }
}
