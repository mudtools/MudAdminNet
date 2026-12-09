using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Dtos.Install;
using MudAdmin.Caching.Redis;
using MudAdmin.Infrastructure.Abstractions.Persistence;
using MudAdmin.Persistence.FreeSql.Install;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Utils;

using StackExchange.Redis;

namespace MudAdmin.Infrastructure.Install;

public sealed partial class InstallService
{
    /// <summary>数据库连接规格（规范化后）。</summary>
    internal sealed record DbSpec(string Provider, string Host, int Port, string Database, string UserName, string Password,
        bool AutoCreate)
    {
        /// <summary>是否为 SQLite 文件库（Database 为绝对文件路径）。</summary>
        public bool IsSqlite => string.Equals(Provider, "sqlite", StringComparison.OrdinalIgnoreCase);

        /// <summary>是否为 Oracle（Database 为服务名/Schema，需提前创建）。</summary>
        public bool IsOracle => string.Equals(Provider, "oracle", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>缓存连接规格（规范化后）。</summary>
    internal sealed record RedisSpec(string Host, int Port, string? Password, int Database);

    /// <summary>管理员规格（规范化后）。</summary>
    internal sealed record AdminSpec(string UserName, string NickName, string Password, string? Email);

    /// <summary>一次安装所需的全部配置。</summary>
    internal sealed record InstallSpec(DbSpec Database, VectorStoreSpec VectorStore, RedisSpec Redis, AdminSpec Admin,
        bool DemoData);

    /// <summary>部署配置中已写入的连接（数据库 + 缓存）。</summary>
    internal sealed record ConfiguredConnection(DbSpec Database, RedisSpec Redis);

    private sealed record DatabaseProbeResult(bool Success, string Message, string? Detail, string? Advice,
        string? Category = null, string? Version = null, bool Installed = false, int TableCount = 0);

    // Redis 探测结果由 MudAdmin.Caching.Redis.RedisProbeResult 提供

    /// <summary>安装步骤失败（携带面向客户的原因与建议）。</summary>
    private sealed class InstallStepException : Exception
    {
        public InstallStepException(string category, string message, string? advice, Exception? inner = null)
            : base(message, inner)
        {
            Category = category;
            Advice = advice;
        }

        public string Category { get; }

        public string? Advice { get; }

        public string StepKey { get; set; } = string.Empty;
    }

    // ———————————————————— 规范化 ————————————————————

    private static InstallSpec NormalizeSpec(InstallExecuteBo request)
    {
        var database = NormalizeDatabase(request.Database);
        return new InstallSpec(database, NormalizeVectorStore(request.VectorStore, database),
            NormalizeRedis(request.Redis), NormalizeAdmin(request.Admin), request.DemoData);
    }

    /// <summary>
    /// 读取部署配置中已有的数据库与缓存连接（appsettings.json / appsettings.Install.json / 环境变量）。
    /// 缺失或不完整时返回 null，由用户在向导中手工填写。
    /// </summary>
    private ConfiguredConnection? ReadConfiguredConnection()
    {
        var connectionString = _configuration["FreeSql:ConnectionString"];
        var redisConfiguration = _configuration["Redis:Configuration"];
        var redisDatabaseText = _configuration["Redis:Database"];
        var provider = _configuration["FreeSql:Provider"];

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
                ParseDatabaseConnectionString(connectionString, provider),
                ParseRedisConfiguration(redisConfiguration, redisDatabase));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>回读安装向导写入的配置文件；文件不存在或非法时返回 null。</summary>
    private IConfiguration? ReadInstallFileConfiguration()
    {
        var path = _options.ConfigFile;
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

    private static string? NullIfWhiteSpace(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>
    /// 使用部署配置中的连接执行安装（托管部署，或运维已手工填写连接串的场景），管理员仍由用户填写。
    /// </summary>
    private InstallSpec BuildConfiguredSpec(InstallAdminBo? admin, bool demoData)
    {
        var configured = ReadConfiguredConnection();
        if (configured is null)
        {
            throw new ServiceException("当前部署未同时提供数据库与缓存连接配置，请在向导中填写连接信息，或联系运维检查部署环境");
        }

        return new InstallSpec(configured.Database, ReadConfiguredVectorStore(configured.Database),
            configured.Redis, NormalizeAdmin(admin), demoData);
    }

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

    private static DbSpec NormalizeDatabase(InstallDatabaseBo? request)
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
        if (ContainsUnsafeConnectionChar(userName))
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

    private static int DefaultPort(string provider) => provider switch
    {
        "sqlserver" => 1433,
        "postgresql" => 5432,
        "oracle" => 1521,
        _ => 3306
    };

    /// <summary>按数据库类型校验库名/服务名，避免把不安全字符拼进 DDL。</summary>
    private static bool ValidateDatabaseName(string provider, string? database, out string message)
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

    private static RedisSpec NormalizeRedis(InstallRedisBo? request)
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

    private static AdminSpec NormalizeAdmin(InstallAdminBo? request)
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

    private static void ValidateAdmin(AdminSpec admin)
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

    // ———————————————————— 连接与探测 ————————————————————

    /// <summary>
    /// 安装期探测实例：**必须保留参数化**。探测语句使用 <c>@name</c>/<c>@schema</c> 占位符，
    /// 若开启 <c>UseNoneCommandParameter(true)</c>（"不使用参数化、直接拼接"），FreeSql 不会为原始
    /// Ado.Sql 注册 DbParameter，MySQL 驱动会抛 "Parameter '@name' must be defined"，导致账号密码
    /// 正确也报"数据库连接失败"；SQLite 更会静默按 NULL 处理把 COUNT 查成 0。
    /// </summary>
    private static IFreeSql BuildProbeSql(string connectionString, string provider)
        => InstallDatabaseFactory.CreateProbe(provider, connectionString);

    private IFreeSql BuildInstallSql(DbSpec database)
        => InstallDatabaseFactory.CreateInstall(database.Provider,
            BuildDatabaseConnectionString(database, includeDatabase: true), _options.ModuleAssemblies);

    private static string BuildDatabaseConnectionString(DbSpec database, bool includeDatabase)
    {
        // SQLite 的 Database 即数据库文件绝对路径，无需主机/账号/库名参数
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

    private static string QuoteConnectionValue(string value)
        => value.Any(c => c is ';' or '"' or '\'' || char.IsWhiteSpace(c))
            ? $"\"{value.Replace("\"", "\"\"")}\""
            : value;

    /// <summary>主机/用户名禁止字符，避免连接串参数注入。</summary>
    private static bool ContainsUnsafeConnectionChar(string value)
        => value.Any(c => c is ';' or '=' or ',' or '\'' or '"' || char.IsWhiteSpace(c) || char.IsControl(c));

    /// <summary>
    /// 把已校验的库名/常量安全写成 SQL 字面量。
    /// 安装期探测**不能**使用 FreeSql 原始 Ado 的匿名对象参数：3.5.311 的 MySQL Provider（MySql.Data）
    /// 不会为其登记 DbParameter，执行时报 "Parameter '@name' must be defined"（SQLite 则静默按 NULL 处理），
    /// 结果就是账号密码全对也提示"数据库连接失败"。这里的入参都已过正则白名单校验，转义单引号即可。
    /// </summary>
    private static string SqlLiteral(string value) => "'" + value.Replace("'", "''") + "'";

    private static async Task<int> CountTablesAsync(IFreeSql fsql, string provider, string database,
        CancellationToken cancellationToken)
    {
        var sql = provider switch
        {
            "sqlite" => "SELECT COUNT(1) FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'",
            "sqlserver" => "SELECT COUNT(1) FROM sys.tables WHERE is_ms_shipped = 0",
            "postgresql" => "SELECT COUNT(1) FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE'",
            "oracle" => "SELECT COUNT(1) FROM user_tables",
            _ => $"SELECT COUNT(1) FROM information_schema.TABLES WHERE TABLE_SCHEMA = {SqlLiteral(database)} AND TABLE_TYPE = 'BASE TABLE'"
        };

        var value = await fsql.Ado.ExecuteScalarAsync(sql, cancellationToken: cancellationToken);
        return Convert.ToInt32(value ?? 0, CultureInfo.InvariantCulture);
    }

    /// <summary>已安装状态校正的"库是否存在"探活上限：网络不可达时不让启动流程与状态接口长时间挂住。</summary>
    private static readonly TimeSpan DatabaseExistsProbeTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// 探活确认部署配置指向的网络库是否仍然存在（MySQL 实例/数据卷重建后库会被删掉，
    /// 而部署目录里仍残留 <c>install-state.json</c> 的 installed 标记）。
    /// 只在**明确**回答"库不存在"时返回 false；连不上、认证失败、超时、方言无法判定（Oracle 的库即用户）
    /// 一律返回 true，避免数据库短暂不可用时把已安装系统误打回安装向导。
    /// </summary>
    private async Task<bool> NetworkDatabaseExistsAsync(DbSpec database, CancellationToken cancellationToken)
    {
        var sql = BuildDatabaseExistsSql(database.Provider, database.Database);
        if (sql is null)
        {
            return true;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(DatabaseExistsProbeTimeout);
        try
        {
            // 连接维护库（不带目标库）：MySQL 目标库不存在时也能连上并读 information_schema
            using var fsql = BuildProbeSql(BuildDatabaseConnectionString(database, includeDatabase: false), database.Provider);
            var value = await fsql.Ado.ExecuteScalarAsync(sql, cancellationToken: timeout.Token);
            return Convert.ToInt32(value ?? 0, CultureInfo.InvariantCulture) > 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Log.LogProbeDatabaseExistsFailed(_logger, ex, database.Provider, database.Host, database.Port);
            return true;
        }
    }

    /// <summary>
    /// 各数据库方言的"库是否存在"查询（库名内联为转义字面量，原因见 <see cref="SqlLiteral"/>）。
    /// Oracle 的"库"是用户/schema，无法在连接维护库的前提下判定目标库缺失，返回 null（不做判定）。
    /// </summary>
    internal static string? BuildDatabaseExistsSql(string provider, string database)
    {
        var literal = SqlLiteral(database);
        return (provider ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "mysql" => $"SELECT COUNT(1) FROM information_schema.SCHEMATA WHERE SCHEMA_NAME = {literal}",
            "sqlserver" => $"SELECT CASE WHEN DB_ID({literal}) IS NULL THEN 0 ELSE 1 END",
            "postgresql" => $"SELECT COUNT(1) FROM pg_database WHERE datname = {literal}",
            _ => null
        };
    }

    /// <summary>列出目标库现有业务表名。</summary>
    private static async Task<List<string>> ListTablesAsync(IFreeSql fsql, string provider, string database,
        CancellationToken cancellationToken)
    {
        var sql = provider switch
        {
            "sqlite" => "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'",
            "sqlserver" => "SELECT name FROM sys.tables WHERE is_ms_shipped = 0",
            "postgresql" => "SELECT table_name FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE'",
            "oracle" => "SELECT table_name FROM user_tables",
            _ => $"SELECT TABLE_NAME FROM information_schema.TABLES WHERE TABLE_SCHEMA = {SqlLiteral(database)} AND TABLE_TYPE = 'BASE TABLE'"
        };

        var rows = await fsql.Ado.QueryAsync<string>(sql, cancellationToken: cancellationToken);
        return rows.Where(name => !string.IsNullOrWhiteSpace(name)).ToList();
    }

    /// <summary>本系统显式映射的表名集合（来自启动时已配置的实体映射，不连库）。</summary>
    private HashSet<string> OwnTableNames()
    {
        var names = FreeSqlEntityMappings.TableNames.Values.ToList();
        if (names.Count == 0)
        {
            // 映射尚未在当前进程配置（极端情形）：用内存库构建一次元数据
            using var meta = BuildProbeSql("Data Source=:memory:", "sqlite");
            meta.ConfigureEntityMappings(typeof(MudAdmin.Persistence.FreeSql.Persistence.EntityMappings.SystemEntityMappings).Assembly, _options.ModuleAssemblies);
            names = FreeSqlEntityMappings.TableNames.Values.ToList();
        }

        return new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 现有表是否全部属于本系统且均为空表（连接配置已手工填写时，服务启动会按 CodeFirst 先同步出空表）。
    /// 存在陌生表或任一业务数据即返回 false，避免首次安装覆盖已有系统数据。
    /// </summary>
    private async Task<bool> OnlyEmptyOwnTablesAsync(DbSpec database, CancellationToken cancellationToken)
    {
        try
        {
            using var fsql = BuildProbeSql(BuildDatabaseConnectionString(database, includeDatabase: true), database.Provider);
            var tables = await ListTablesAsync(fsql, database.Provider, database.Database, cancellationToken);
            if (tables.Count == 0)
            {
                return true;
            }

            var own = OwnTableNames();
            // Quartz AdoJobStore 表（QRTZ_ 前缀）同属本系统部署，允许随安装继续
            foreach (var table in tables)
            {
                if (!own.Contains(table) && !table.StartsWith("qrtz_", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                if (await fsql.Ado.ExecuteScalarAsync(BuildHasRowsSql(database.Provider, table),
                        cancellationToken: cancellationToken) is not null)
                {
                    return false;
                }
            }

            return true;
        }
        catch (Exception ex)
        {
            Log.LogProbeReadTableFailed(_logger, ex);
            return false;
        }
    }

    internal static string BuildHasRowsSql(string provider, string table)
    {
        var name = table.Replace("\"", "\"\"", StringComparison.Ordinal);
        return provider.Trim().ToLowerInvariant() switch
        {
            "sqlserver" => $"SELECT TOP 1 1 FROM [{name.Replace("]", "]]", StringComparison.Ordinal)}]",
            "oracle" => $"SELECT 1 FROM \"{name}\" WHERE ROWNUM <= 1",
            "mysql" => $"SELECT 1 FROM `{name.Replace("`", "``", StringComparison.Ordinal)}` LIMIT 1",
            _ => $"SELECT 1 FROM \"{name}\" LIMIT 1"
        };
    }

    /// <summary>检查安装标记；Oracle 的表/列名由 FreeSql 以小写引号创建，需保持大小写。</summary>
    private static async Task<bool> HasInstallMarkerAsync(IFreeSql fsql, string provider, CancellationToken cancellationToken)
    {
        try
        {
            var key = SqlLiteral(InstallSeedData.InstallTimeKey);
            var sql = provider == "oracle"
                ? $"SELECT COUNT(1) FROM \"sys_config\" WHERE \"config_key\" = {key}"
                : $"SELECT COUNT(1) FROM sys_config WHERE config_key = {key}";
            var marker = await fsql.Ado.ExecuteScalarAsync(sql, cancellationToken: cancellationToken);
            return Convert.ToInt32(marker ?? 0, CultureInfo.InvariantCulture) > 0;
        }
        catch
        {
            return false;
        }
    }

    private async Task<DatabaseProbeResult> ProbeDatabaseAsync(DbSpec database, CancellationToken cancellationToken)
    {
        try
        {
            return database.Provider switch
            {
                "sqlite" => await ProbeSqliteAsync(database, cancellationToken),
                "sqlserver" => await ProbeSqlServerAsync(database, cancellationToken),
                "postgresql" => await ProbePostgreSqlAsync(database, cancellationToken),
                "oracle" => await ProbeOracleAsync(database, cancellationToken),
                _ => await ProbeMySqlAsync(database, cancellationToken)
            };
        }
        catch (Exception ex)
        {
            // 原始驱动异常（如 Access denied / 版本不支持）只写日志：对外仍返回分类后的中文提示，且不含密码
            Log.LogProbeDatabaseFailed(_logger, ex, database.Provider, database.Host, database.Port, database.UserName);
            var (category, message, advice) = ClassifyDatabaseError(ex);
            return new DatabaseProbeResult(false, message, null, advice, category);
        }
    }

    /// <summary>SQLite 探测：文件不存在时按自动创建策略判断，存在时校验版本与安装标记。</summary>
    private static async Task<DatabaseProbeResult> ProbeSqliteAsync(DbSpec database, CancellationToken cancellationToken)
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

        using var fsql = BuildProbeSql(BuildDatabaseConnectionString(database, includeDatabase: true), "sqlite");
        var version = Convert.ToString(await fsql.Ado.ExecuteScalarAsync("SELECT sqlite_version()",
            cancellationToken: cancellationToken), CultureInfo.InvariantCulture) ?? string.Empty;
        var tableCount = await CountTablesAsync(fsql, "sqlite", database.Database, cancellationToken);
        var installed = tableCount > 0 && await HasInstallMarkerAsync(fsql, "sqlite", cancellationToken);

        var detail = $"SQLite {version}；数据库文件已存在；现有表 {tableCount} 张";
        return new DatabaseProbeResult(true, "连接成功", detail, null, "ok", version, installed, tableCount);
    }

    private static async Task<DatabaseProbeResult> ProbeMySqlAsync(DbSpec database, CancellationToken cancellationToken)
    {
        using var server = BuildProbeSql(BuildDatabaseConnectionString(database, includeDatabase: false), "mysql");
        var version = Convert.ToString(await server.Ado.ExecuteScalarAsync("SELECT VERSION()",
            cancellationToken: cancellationToken), CultureInfo.InvariantCulture) ?? string.Empty;
        if (!version.StartsWith("8.", StringComparison.Ordinal))
        {
            return new DatabaseProbeResult(false, "当前仅支持 MySQL 8，请升级或更换数据库实例",
                version, "请使用 MySQL 8.0 及以上版本的数据库。", "version", version);
        }

        var name = SqlLiteral(database.Database);
        var exists = Convert.ToInt32(await server.Ado.ExecuteScalarAsync(
            $"SELECT COUNT(1) FROM information_schema.SCHEMATA WHERE SCHEMA_NAME = {name}",
            cancellationToken: cancellationToken), CultureInfo.InvariantCulture) > 0;

        if (!exists && !database.AutoCreate)
        {
            return new DatabaseProbeResult(false, "数据库不存在，请先创建或勾选自动创建",
                null, "请让运维创建数据库，或返回上一步勾选“数据库不存在时自动创建”。", "data", version, false, 0);
        }

        var tableCount = 0;
        var installed = false;
        if (exists)
        {
            var charset = Convert.ToString(await server.Ado.ExecuteScalarAsync(
                $"SELECT DEFAULT_CHARACTER_SET_NAME FROM information_schema.SCHEMATA WHERE SCHEMA_NAME = {name}",
                cancellationToken: cancellationToken), CultureInfo.InvariantCulture) ?? string.Empty;
            if (!string.Equals(charset, "utf8mb4", StringComparison.OrdinalIgnoreCase))
            {
                return new DatabaseProbeResult(false, "数据库字符集不是 utf8mb4",
                    $"当前字符集：{charset}", "请让运维将数据库字符集调整为 utf8mb4，或使用新的数据库。", "charset", version);
            }

            using var target = BuildProbeSql(BuildDatabaseConnectionString(database, includeDatabase: true), "mysql");
            tableCount = await CountTablesAsync(target, "mysql", database.Database, cancellationToken);
            installed = tableCount > 0 && await HasInstallMarkerAsync(target, "mysql", cancellationToken);
        }

        var detail = $"MySQL {version}；数据库{(exists ? "已存在" : "将自动创建")}；字符集 utf8mb4；现有表 {tableCount} 张";
        return new DatabaseProbeResult(true, "连接成功", detail, null, "ok", version, installed, tableCount);
    }

    private static async Task<DatabaseProbeResult> ProbeSqlServerAsync(DbSpec database, CancellationToken cancellationToken)
    {
        using var server = BuildProbeSql(BuildDatabaseConnectionString(database, includeDatabase: false), "sqlserver");
        var version = Convert.ToString(await server.Ado.ExecuteScalarAsync(
            "SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(64))",
            cancellationToken: cancellationToken), CultureInfo.InvariantCulture) ?? string.Empty;

        var exists = Convert.ToInt32(await server.Ado.ExecuteScalarAsync(
            $"SELECT CASE WHEN DB_ID({SqlLiteral(database.Database)}) IS NULL THEN 0 ELSE 1 END",
            cancellationToken: cancellationToken), CultureInfo.InvariantCulture) > 0;

        if (!exists && !database.AutoCreate)
        {
            return new DatabaseProbeResult(false, "数据库不存在，请先创建或勾选自动创建",
                null, "请让运维创建数据库，或返回上一步勾选“数据库不存在时自动创建”。", "data", version, false, 0);
        }

        var tableCount = 0;
        var installed = false;
        if (exists)
        {
            using var target = BuildProbeSql(BuildDatabaseConnectionString(database, includeDatabase: true), "sqlserver");
            tableCount = await CountTablesAsync(target, "sqlserver", database.Database, cancellationToken);
            installed = tableCount > 0 && await HasInstallMarkerAsync(target, "sqlserver", cancellationToken);
        }

        var detail = $"SQL Server {version}；数据库{(exists ? "已存在" : "将自动创建")}；现有表 {tableCount} 张";
        return new DatabaseProbeResult(true, "连接成功", detail, null, "ok", version, installed, tableCount);
    }

    private static async Task<DatabaseProbeResult> ProbePostgreSqlAsync(DbSpec database, CancellationToken cancellationToken)
    {
        using var server = BuildProbeSql(BuildDatabaseConnectionString(database, includeDatabase: false), "postgresql");
        var version = Convert.ToString(await server.Ado.ExecuteScalarAsync("SHOW server_version",
            cancellationToken: cancellationToken), CultureInfo.InvariantCulture) ?? string.Empty;

        var exists = Convert.ToInt32(await server.Ado.ExecuteScalarAsync(
            $"SELECT COUNT(1) FROM pg_database WHERE datname = {SqlLiteral(database.Database)}",
            cancellationToken: cancellationToken), CultureInfo.InvariantCulture) > 0;

        if (!exists && !database.AutoCreate)
        {
            return new DatabaseProbeResult(false, "数据库不存在，请先创建或勾选自动创建",
                null, "请让运维创建数据库，或返回上一步勾选“数据库不存在时自动创建”。", "data", version, false, 0);
        }

        var tableCount = 0;
        var installed = false;
        if (exists)
        {
            using var target = BuildProbeSql(BuildDatabaseConnectionString(database, includeDatabase: true), "postgresql");
            tableCount = await CountTablesAsync(target, "postgresql", database.Database, cancellationToken);
            installed = tableCount > 0 && await HasInstallMarkerAsync(target, "postgresql", cancellationToken);
        }

        var detail = $"PostgreSQL {version}；数据库{(exists ? "已存在" : "将自动创建")}；现有表 {tableCount} 张";
        return new DatabaseProbeResult(true, "连接成功", detail, null, "ok", version, installed, tableCount);
    }

    /// <summary>Oracle 探测：连接成功即表示服务/Schema 可用，不支持自动建库。</summary>
    private static async Task<DatabaseProbeResult> ProbeOracleAsync(DbSpec database, CancellationToken cancellationToken)
    {
        using var target = BuildProbeSql(BuildDatabaseConnectionString(database, includeDatabase: true), "oracle");
        var version = Convert.ToString(await target.Ado.ExecuteScalarAsync(
            "SELECT version FROM product_component_version WHERE product LIKE 'Oracle Database%'",
            cancellationToken: cancellationToken), CultureInfo.InvariantCulture) ?? string.Empty;

        var tableCount = await CountTablesAsync(target, "oracle", database.Database, cancellationToken);
        var installed = tableCount > 0 && await HasInstallMarkerAsync(target, "oracle", cancellationToken);

        var detail = $"Oracle {version}；Schema {database.UserName}；现有表 {tableCount} 张";
        return new DatabaseProbeResult(true, "连接成功", detail, null, "ok", version, installed, tableCount);
    }

    private async Task<RedisProbeResult> ProbeRedisAsync(RedisSpec redis, CancellationToken cancellationToken)
    {
        try
        {
            return await RedisProbe.ProbeAsync(BuildRedisConfiguration(redis), ProbeTimeout, cancellationToken);
        }
        catch (Exception ex)
        {
            Log.LogProbeRedisFailed(_logger, ex, redis.Host, redis.Port, redis.Database);
            return RedisProbe.Classify(ex);
        }
    }

    private static (string Category, string Message, string Advice) ClassifyDatabaseError(Exception exception)
    {
        var text = (exception.Message + " " + exception.InnerException?.Message).ToLowerInvariant();

        if (text.Contains("unable to open database file") || text.Contains("sqlite error 14"))
        {
            return ("data", "无法打开数据库文件", "请检查数据库文件路径是否正确、所在目录是否可写，然后重试。");
        }
        if (text.Contains("file is not a database") || text.Contains("file is encrypted") || text.Contains("not a database"))
        {
            return ("data", "数据库文件格式不正确", "请选择一个全新的 SQLite 文件路径，或联系运维确认文件未被损坏。");
        }
        if (text.Contains("database is locked") || text.Contains("sqlite error 5"))
        {
            return ("busy", "数据库文件正被占用", "请关闭其他正在使用该数据库文件的程序后重试。");
        }
        if (text.Contains("readonly") || text.Contains("read-only"))
        {
            return ("permission", "数据库文件不可写", "请检查数据库文件及其目录的写入权限后重试。");
        }
        if (text.Contains("ora-01017") || text.Contains("invalid username/password") || text.Contains("login failed"))
        {
            return ("auth", "数据库账号或密码不正确", "请核对用户名、密码，以及数据库账号是否允许从当前服务器访问。");
        }
        if (text.Contains("ora-12505") || text.Contains("ora-12514") || text.Contains("ora-12154")
            || text.Contains("listener") || text.Contains("service name"))
        {
            return ("network", "无法连接 Oracle 服务", "请核对服务名、主机与端口，并确认监听器已启动。");
        }
        if (text.Contains("access denied") || text.Contains("authentication") || text.Contains("password"))
        {
            return ("auth", "数据库账号或密码不正确", "请核对用户名、密码，以及数据库账号是否允许从当前服务器访问。");
        }
        if (text.Contains("unknown database") || text.Contains("cannot open database")
            || text.Contains("does not exist"))
        {
            return ("data", "数据库不存在", "请勾选“数据库不存在时自动创建”，或让运维先创建数据库。");
        }
        if (text.Contains("denied") || text.Contains("privilege") || text.Contains("permission"))
        {
            return ("permission", "数据库账号权限不足", "安装需要建库和建表权限，请更换账号或由运维授权。");
        }
        if (text.Contains("timeout") || text.Contains("timed out") || text.Contains("unable to connect")
            || text.Contains("connection refused") || text.Contains("no such host") || text.Contains("network"))
        {
            return ("network", "无法连接数据库", "请检查主机、端口、防火墙，并确认数据库服务已启动。");
        }
        return ("internal", "数据库连接失败", "请检查连接信息后重试；若仍失败，请下载日志并联系技术支持。");
    }

    // Redis 错误分类随实现下沉到 MudAdmin.Caching.Redis.RedisProbe.Classify

    private static async Task EnsureDatabaseAsync(DbSpec database, CancellationToken cancellationToken)
    {
        if (database.IsSqlite)
        {
            if (!database.AutoCreate && !File.Exists(database.Database))
            {
                throw new InstallStepException("data", "数据库文件不存在", "请让运维创建数据库文件，或返回上一步勾选自动创建。");
            }

            try
            {
                var directory = Path.GetDirectoryName(database.Database);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }
                // 打开一次连接即完成文件创建（Microsoft.Data.Sqlite 默认 ReadWriteCreate）
                using var probe = BuildProbeSql(BuildDatabaseConnectionString(database, includeDatabase: true), "sqlite");
                await probe.Ado.ExecuteScalarAsync("SELECT 1", cancellationToken: cancellationToken);
            }
            catch (Exception ex) when (ex is not InstallStepException)
            {
                var (category, message, advice) = ClassifyDatabaseError(ex);
                throw new InstallStepException(category, message, advice, ex);
            }
            return;
        }

        if (database.IsOracle)
        {
            // Oracle 的 Schema/服务需由 DBA 预先创建，这里只验证连接可用
            try
            {
                using var target = BuildProbeSql(BuildDatabaseConnectionString(database, includeDatabase: true), "oracle");
                await target.Ado.ExecuteScalarAsync("SELECT 1 FROM DUAL", cancellationToken: cancellationToken);
            }
            catch (Exception ex)
            {
                var (category, message, advice) = ClassifyDatabaseError(ex);
                throw new InstallStepException(category, message, advice, ex);
            }
            return;
        }

        if (database.Provider == "sqlserver")
        {
            using var sqlServer = BuildProbeSql(BuildDatabaseConnectionString(database, includeDatabase: false), "sqlserver");
            var sqlServerExists = Convert.ToInt32(await sqlServer.Ado.ExecuteScalarAsync(
                $"SELECT CASE WHEN DB_ID({SqlLiteral(database.Database)}) IS NULL THEN 0 ELSE 1 END",
                cancellationToken: cancellationToken), CultureInfo.InvariantCulture) > 0;
            if (sqlServerExists)
            {
                return;
            }
            if (!database.AutoCreate)
            {
                throw new InstallStepException("data", "数据库不存在", "请让运维创建数据库，或返回上一步勾选自动创建。");
            }

            try
            {
                await sqlServer.Ado.ExecuteNonQueryAsync(
                    $"IF DB_ID(N'{database.Database}') IS NULL CREATE DATABASE [{database.Database}]",
                    cancellationToken: cancellationToken);
            }
            catch (Exception ex)
            {
                var (category, message, advice) = ClassifyDatabaseError(ex);
                throw new InstallStepException(category, message, advice, ex);
            }
            return;
        }

        if (database.Provider == "postgresql")
        {
            using var postgres = BuildProbeSql(BuildDatabaseConnectionString(database, includeDatabase: false), "postgresql");
            var postgresExists = Convert.ToInt32(await postgres.Ado.ExecuteScalarAsync(
                $"SELECT COUNT(1) FROM pg_database WHERE datname = {SqlLiteral(database.Database)}",
                cancellationToken: cancellationToken), CultureInfo.InvariantCulture) > 0;
            if (postgresExists)
            {
                return;
            }
            if (!database.AutoCreate)
            {
                throw new InstallStepException("data", "数据库不存在", "请让运维创建数据库，或返回上一步勾选自动创建。");
            }

            try
            {
                await postgres.Ado.ExecuteNonQueryAsync($"CREATE DATABASE \"{database.Database}\"",
                    cancellationToken: cancellationToken);
            }
            catch (Exception ex)
            {
                var (category, message, advice) = ClassifyDatabaseError(ex);
                throw new InstallStepException(category, message, advice, ex);
            }
            return;
        }

        using var server = BuildProbeSql(BuildDatabaseConnectionString(database, includeDatabase: false), "mysql");
        var exists = Convert.ToInt32(await server.Ado.ExecuteScalarAsync(
            $"SELECT COUNT(1) FROM information_schema.SCHEMATA WHERE SCHEMA_NAME = {SqlLiteral(database.Database)}",
            cancellationToken: cancellationToken), CultureInfo.InvariantCulture) > 0;

        if (exists)
        {
            return;
        }
        if (!database.AutoCreate)
        {
            throw new InstallStepException("data", "数据库不存在", "请让运维创建数据库，或返回上一步勾选自动创建。");
        }

        try
        {
            await server.Ado.ExecuteNonQueryAsync(
                $"CREATE DATABASE IF NOT EXISTS `{database.Database}` DEFAULT CHARACTER SET utf8mb4 COLLATE utf8mb4_general_ci",
                cancellationToken: cancellationToken);
        }
        catch (Exception ex)
        {
            var (category, message, advice) = ClassifyDatabaseError(ex);
            throw new InstallStepException(category, message, advice, ex);
        }
    }

    private static string Fingerprint(InstallSpec spec)
    {
        var text = string.Join('\n',
            spec.Database.Provider,
            spec.Database.Host,
            spec.Database.Port,
            spec.Database.Database,
            spec.Database.UserName,
            spec.Database.Password,
            spec.Database.AutoCreate,
            spec.Redis.Host,
            spec.Redis.Port,
            spec.Redis.Password,
            spec.Redis.Database,
            spec.Admin.UserName,
            spec.Admin.NickName,
            spec.Admin.Password,
            spec.Admin.Email,
            spec.DemoData,
            // 向量配置变化必须重置步骤进度（PRD-22 D11）：改了提供程序/连接串后不能跳过向量校验与配置写入
            spec.VectorStore.Provider,
            spec.VectorStore.PgVectorConnectionString,
            spec.VectorStore.QdrantEndpoint,
            spec.VectorStore.QdrantApiKey ?? string.Empty);

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    }

    /// <summary>判断上次安装的目标库是否与本次一致（忽略密码），用于允许失败重试。</summary>
    private static bool SameTarget(InstallConnectionState? previous, DbSpec database)
        => previous is not null
           && string.Equals(previous.DatabaseProvider ?? "mysql", database.Provider, StringComparison.OrdinalIgnoreCase)
           && string.Equals(previous.DatabaseHost, database.Host, StringComparison.OrdinalIgnoreCase)
           && (previous.DatabasePort ?? 0) == database.Port
           && string.Equals(previous.DatabaseName, database.Database, StringComparison.Ordinal)
           && string.Equals(previous.DatabaseUserName, database.UserName, StringComparison.OrdinalIgnoreCase);

    private static InstallConnectionState ToConnectionState(DbSpec database, RedisSpec redis) => new()
    {
        DatabaseProvider = database.Provider,
        DatabaseHost = database.Host,
        DatabasePort = database.IsSqlite ? null : database.Port,
        DatabaseName = database.Database,
        DatabaseUserName = database.UserName,
        RedisHost = redis.Host,
        RedisPort = redis.Port,
        RedisDatabase = redis.Database
    };

    private static InstallConnectionVo? ToConnectionVo(InstallConnectionState? state)
        => state is null
            ? null
            : new InstallConnectionVo(state.DatabaseHost, state.DatabasePort, state.DatabaseName, state.DatabaseUserName,
                state.RedisHost, state.RedisPort, state.RedisDatabase, state.DatabaseProvider ?? "mysql");

    /// <summary>本分部日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "读取目标库表清单失败，按存在陌生表处理")]
        public static partial void LogProbeReadTableFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "数据库探测异常：{Provider} {Host}:{Port} 用户={UserName}")]
        public static partial void LogProbeDatabaseFailed(ILogger logger, Exception exception, string provider, string host,
            int port, string userName);

        [LoggerMessage(Level = LogLevel.Warning, Message = "缓存探测异常：{Host}:{Port} 库={Database}")]
        public static partial void LogProbeRedisFailed(ILogger logger, Exception exception, string host, int port, int database);

        [LoggerMessage(Level = LogLevel.Warning, Message = "已安装状态校正探活失败（按库仍存在处理）：{Provider} {Host}:{Port}")]
        public static partial void LogProbeDatabaseExistsFailed(ILogger logger, Exception exception, string provider, string host,
            int port);
    }
}
