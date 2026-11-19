using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

using FreeSql;

using RuoYi.Api.Contracts.Dtos.Install;
using RuoYi.Infrastructure.Persistence.EntityMappings;
using RuoYi.SharedKernel.Exceptions;

using StackExchange.Redis;

namespace RuoYi.Infrastructure.Install;

public sealed partial class InstallService
{
    /// <summary>数据库连接规格（规范化后）。</summary>
    internal sealed record DbSpec(string Provider, string Host, int Port, string Database, string UserName, string Password,
        bool AutoCreate)
    {
        /// <summary>是否为 SQLite 文件库（Database 为绝对文件路径）。</summary>
        public bool IsSqlite => string.Equals(Provider, "sqlite", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>缓存连接规格（规范化后）。</summary>
    internal sealed record RedisSpec(string Host, int Port, string? Password, int Database);

    /// <summary>管理员规格（规范化后）。</summary>
    internal sealed record AdminSpec(string UserName, string NickName, string Password, string? Email);

    /// <summary>一次安装所需的全部配置。</summary>
    internal sealed record InstallSpec(DbSpec Database, RedisSpec Redis, AdminSpec Admin);

    private sealed record DatabaseProbeResult(bool Success, string Message, string? Detail, string? Advice,
        string? Category = null, string? Version = null, bool Installed = false, int TableCount = 0);

    private sealed record RedisProbeResult(bool Success, string Message, string? Detail, string? Advice, string? Category = null);

    /// <summary>安装步骤失败（携带面向客户的原因与建议）。</summary>
    private sealed class InstallStepException : Exception
    {
        public InstallStepException(string category, string message, string advice, Exception? inner = null)
            : base(message, inner)
        {
            Category = category;
            Advice = advice;
        }

        public string Category { get; }

        public string Advice { get; }

        public string StepKey { get; set; } = string.Empty;
    }

    // ———————————————————— 规范化 ————————————————————

    private static InstallSpec NormalizeSpec(InstallExecuteBo request)
        => new(NormalizeDatabase(request.Database), NormalizeRedis(request.Redis), NormalizeAdmin(request.Admin));

    /// <summary>
    /// 托管模式下连接配置由环境变量/编排托管，向导只读取当前配置，管理员仍由用户填写。
    /// </summary>
    private InstallSpec BuildManagedSpec(InstallAdminBo? admin)
    {
        var connectionString = _configuration["FreeSql:ConnectionString"];
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new ServiceException("当前部署未提供数据库连接配置，请联系运维检查部署环境");
        }

        var redisConfiguration = _configuration["Redis:Configuration"];
        if (string.IsNullOrWhiteSpace(redisConfiguration))
        {
            throw new ServiceException("当前部署未提供缓存连接配置，请联系运维检查部署环境");
        }

        return new InstallSpec(ParseDatabaseConnectionString(connectionString, _configuration["FreeSql:Provider"]),
            ParseRedisConfiguration(redisConfiguration), NormalizeAdmin(admin));
    }

    private static DbSpec ParseDatabaseConnectionString(string connectionString, string? provider)
    {
        var normalizedProvider = string.IsNullOrWhiteSpace(provider) ? "mysql" : provider.Trim().ToLowerInvariant();
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var segment in connectionString.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var index = segment.IndexOf('=');
            if (index > 0)
            {
                values[segment[..index].Trim()] = segment[(index + 1)..].Trim().Trim('"', '\'');
            }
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
            return new DbSpec("sqlite", string.Empty, 0, path, string.Empty, string.Empty, AutoCreate: false);
        }

        var host = Get("Server", "Data Source", "Host");
        var database = Get("Database", "Initial Catalog");
        var userName = Get("Uid", "User ID", "User", "Username");
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(database) || string.IsNullOrWhiteSpace(userName))
        {
            throw new ServiceException("当前部署的数据库连接配置不完整，请联系运维检查部署环境");
        }

        var portText = Get("Port");
        var port = int.TryParse(portText, out var parsedPort) ? parsedPort : 3306;
        // 兼容 Server=host:port 的写法；仅单冒号且冒号后为纯数字时拆分（避免误拆 IPv6）
        if (string.IsNullOrWhiteSpace(portText) && host.Count(c => c == ':') == 1)
        {
            var colon = host.LastIndexOf(':');
            if (colon > 0 && int.TryParse(host[(colon + 1)..], out var inlinePort))
            {
                host = host[..colon];
                port = inlinePort;
            }
        }
        return new DbSpec("mysql", host, port, database, userName, Get("Pwd", "Password"), AutoCreate: false);
    }

    private static RedisSpec ParseRedisConfiguration(string configuration)
    {
        var parts = configuration.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var endpoint = parts.FirstOrDefault() ?? string.Empty;
        var host = endpoint;
        var port = 6379;
        var colon = endpoint.LastIndexOf(':');
        if (colon > 0)
        {
            host = endpoint[..colon];
            if (int.TryParse(endpoint[(colon + 1)..], out var parsedPort))
            {
                port = parsedPort;
            }
        }

        string? password = null;
        var database = 0;
        foreach (var part in parts.Skip(1))
        {
            var index = part.IndexOf('=');
            if (index <= 0)
            {
                continue;
            }
            var key = part[..index].Trim();
            var value = part[(index + 1)..].Trim().Trim('"');
            if (string.Equals(key, "password", StringComparison.OrdinalIgnoreCase))
            {
                password = value;
            }
            else if (string.Equals(key, "defaultDatabase", StringComparison.OrdinalIgnoreCase)
                     && int.TryParse(value, out var parsedDatabase))
            {
                database = parsedDatabase;
            }
        }

        return new RedisSpec(host, port, password, database);
    }

    private static DbSpec NormalizeDatabase(InstallDatabaseBo? request)
    {
        if (request is null)
        {
            throw new ServiceException("请填写数据库连接信息");
        }

        var provider = string.IsNullOrWhiteSpace(request.Provider) ? "mysql" : request.Provider.Trim().ToLowerInvariant();
        if (provider is not ("mysql" or "sqlite"))
        {
            throw new ServiceException("暂不支持该数据库类型，请选择 MySQL 8 或 SQLite");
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
        if (!HostRegex.IsMatch(host))
        {
            throw new ServiceException("数据库主机地址格式不正确，请填写 IP 或域名");
        }

        var port = request.Port ?? 3306;
        if (port is < 1 or > 65535)
        {
            throw new ServiceException("数据库端口必须在 1-65535 之间");
        }

        var database = request.Database?.Trim();
        if (string.IsNullOrWhiteSpace(database) || !DatabaseNameRegex.IsMatch(database))
        {
            throw new ServiceException("数据库名只能包含字母、数字、下划线或短横线");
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

        return new DbSpec("mysql", host, port, database, userName, password, request.AutoCreateDatabase);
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
        if (!HostRegex.IsMatch(host))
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

        return new RedisSpec(host, port, password, database);
    }

    private static AdminSpec NormalizeAdmin(InstallAdminBo? request)
    {
        if (request is null)
        {
            throw new ServiceException("请填写管理员账号信息");
        }

        var userName = request.UserName?.Trim();
        if (string.IsNullOrWhiteSpace(userName) || !UserNameRegex.IsMatch(userName))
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
        if (!string.IsNullOrEmpty(email) && (email.Length > 50 || !EmailRegex.IsMatch(email)))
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

    private static DataType ToDataType(DbSpec database)
        => database.IsSqlite ? DataType.Sqlite : DataType.MySql;

    private static IFreeSql BuildProbeSql(string connectionString, DataType dataType)
        => new FreeSqlBuilder()
            .UseConnectionString(dataType, connectionString)
            .UseAutoSyncStructure(false)
            .UseNoneCommandParameter(true)
            .Build();

    private IFreeSql BuildInstallSql(DbSpec database)
    {
        var fsql = new FreeSqlBuilder()
            .UseConnectionString(ToDataType(database), BuildDatabaseConnectionString(database, includeDatabase: true))
            .UseAutoSyncStructure(true)
            .UseNoneCommandParameter(true)
            .Build();
        fsql.ConfigureEntityMappings(_options.ModuleAssemblies);
        return fsql;
    }

    private static string BuildDatabaseConnectionString(DbSpec database, bool includeDatabase)
    {
        // SQLite 的 Database 即数据库文件绝对路径，无需主机/账号/库名参数
        if (database.IsSqlite)
        {
            return $"Data Source={database.Database};";
        }

        var builder = new StringBuilder();
        builder.Append("Server=").Append(database.Host).Append(';');
        builder.Append("Port=").Append(database.Port).Append(';');
        builder.Append("Uid=").Append(database.UserName).Append(';');
        builder.Append("Pwd=").Append(QuoteConnectionValue(database.Password)).Append(';');
        builder.Append("SslMode=None;AllowPublicKeyRetrieval=True;Connection Timeout=10;Charset=utf8mb4;");
        if (includeDatabase)
        {
            builder.Append("Database=").Append(database.Database).Append(';');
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

    private static string ParseDatabaseName(string connectionString)
    {
        foreach (var segment in connectionString.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var index = segment.IndexOf('=');
            if (index <= 0)
            {
                continue;
            }
            var key = segment[..index].Trim();
            if (string.Equals(key, "Database", StringComparison.OrdinalIgnoreCase))
            {
                return segment[(index + 1)..].Trim().Trim('"', '\'');
            }
        }
        return string.Empty;
    }

    private static async Task<int> CountTablesAsync(IFreeSql fsql, string database, bool isSqlite,
        CancellationToken cancellationToken)
    {
        object? value;
        if (isSqlite)
        {
            value = await fsql.Ado.ExecuteScalarAsync(
                "SELECT COUNT(1) FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'",
                cancellationToken: cancellationToken);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(database))
            {
                return 0;
            }
            value = await fsql.Ado.ExecuteScalarAsync(
                "SELECT COUNT(1) FROM information_schema.TABLES WHERE TABLE_SCHEMA = @schema AND TABLE_TYPE = 'BASE TABLE'",
                new { schema = database });
        }
        return Convert.ToInt32(value ?? 0);
    }

    private async Task<DatabaseProbeResult> ProbeDatabaseAsync(DbSpec database, CancellationToken cancellationToken)
    {
        try
        {
            return database.IsSqlite
                ? await ProbeSqliteAsync(database, cancellationToken)
                : await ProbeMySqlAsync(database, cancellationToken);
        }
        catch (Exception ex)
        {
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

        using var fsql = BuildProbeSql(BuildDatabaseConnectionString(database, includeDatabase: true), DataType.Sqlite);
        var version = Convert.ToString(await fsql.Ado.ExecuteScalarAsync("SELECT sqlite_version()", cancellationToken))
                      ?? string.Empty;
        var tableCount = await CountTablesAsync(fsql, database.Database, isSqlite: true, cancellationToken);
        var installed = false;
        if (tableCount > 0)
        {
            try
            {
                var marker = await fsql.Ado.ExecuteScalarAsync(
                    "SELECT COUNT(1) FROM sys_config WHERE config_key = @key",
                    new { key = InstallSeedData.InstallTimeKey }, cancellationToken);
                installed = Convert.ToInt32(marker ?? 0) > 0;
            }
            catch
            {
                installed = false;
            }
        }

        var detail = $"SQLite {version}；数据库文件已存在；现有表 {tableCount} 张";
        return new DatabaseProbeResult(true, "连接成功", detail, null, "ok", version, installed, tableCount);
    }

    private static async Task<DatabaseProbeResult> ProbeMySqlAsync(DbSpec database, CancellationToken cancellationToken)
    {
        using var server = BuildProbeSql(BuildDatabaseConnectionString(database, includeDatabase: false), DataType.MySql);
        var version = Convert.ToString(await server.Ado.ExecuteScalarAsync("SELECT VERSION()")) ?? string.Empty;
        if (!version.StartsWith("8.", StringComparison.Ordinal))
        {
            return new DatabaseProbeResult(false, "当前仅支持 MySQL 8，请升级或更换数据库实例",
                version, "请使用 MySQL 8.0 及以上版本的数据库。", "version", version);
        }

        var exists = Convert.ToInt32(await server.Ado.ExecuteScalarAsync(
            "SELECT COUNT(1) FROM information_schema.SCHEMATA WHERE SCHEMA_NAME = @name",
            new { name = database.Database })) > 0;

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
                "SELECT DEFAULT_CHARACTER_SET_NAME FROM information_schema.SCHEMATA WHERE SCHEMA_NAME = @name",
                new { name = database.Database })) ?? string.Empty;
            if (!string.Equals(charset, "utf8mb4", StringComparison.OrdinalIgnoreCase))
            {
                return new DatabaseProbeResult(false, "数据库字符集不是 utf8mb4",
                    $"当前字符集：{charset}", "请让运维将数据库字符集调整为 utf8mb4，或使用新的数据库。", "charset", version);
            }

            using var target = BuildProbeSql(BuildDatabaseConnectionString(database, includeDatabase: true), DataType.MySql);
            tableCount = await CountTablesAsync(target, database.Database, isSqlite: false, cancellationToken);
            if (tableCount > 0)
            {
                try
                {
                    var marker = await target.Ado.ExecuteScalarAsync(
                        "SELECT COUNT(1) FROM sys_config WHERE config_key = @key",
                        new { key = InstallSeedData.InstallTimeKey });
                    installed = Convert.ToInt32(marker ?? 0) > 0;
                }
                catch
                {
                    installed = false;
                }
            }
        }

        var detail = $"MySQL {version}；数据库{(exists ? "已存在" : "将自动创建")}；字符集 utf8mb4；现有表 {tableCount} 张";
        return new DatabaseProbeResult(true, "连接成功", detail, null, "ok", version, installed, tableCount);
    }

    private async Task<RedisProbeResult> ProbeRedisAsync(RedisSpec redis, CancellationToken cancellationToken)
    {
        try
        {
            var options = new ConfigurationOptions
            {
                AbortOnConnectFail = false,
                ConnectTimeout = (int)ProbeTimeout.TotalMilliseconds,
                SyncTimeout = (int)ProbeTimeout.TotalMilliseconds,
                ConnectRetry = 1,
                DefaultDatabase = redis.Database
            };
            options.EndPoints.Add(redis.Host, redis.Port);
            if (!string.IsNullOrEmpty(redis.Password))
            {
                options.Password = redis.Password;
            }

            await using var multiplexer = await ConnectionMultiplexer.ConnectAsync(options);
            var stopwatch = Stopwatch.StartNew();
            await multiplexer.GetDatabase(redis.Database).PingAsync();
            stopwatch.Stop();
            return new RedisProbeResult(true, "连接成功", $"响应耗时 {stopwatch.ElapsedMilliseconds} ms", null, "ok");
        }
        catch (Exception ex)
        {
            var (category, message, advice) = ClassifyRedisError(ex);
            return new RedisProbeResult(false, message, null, advice, category);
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
        if (text.Contains("access denied") || text.Contains("authentication") || text.Contains("password"))
        {
            return ("auth", "数据库账号或密码不正确", "请核对用户名、密码，以及数据库账号是否允许从当前服务器访问。");
        }
        if (text.Contains("unknown database"))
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

    private static (string Category, string Message, string Advice) ClassifyRedisError(Exception exception)
    {
        var text = (exception.Message + " " + exception.InnerException?.Message).ToLowerInvariant();

        if (text.Contains("password") || text.Contains("authentication") || text.Contains("wrongpass") || text.Contains("auth"))
        {
            return ("auth", "缓存密码不正确", "请核对缓存密码；没有密码时请留空。");
        }
        if (text.Contains("timeout") || text.Contains("timed out") || text.Contains("unable to connect")
            || text.Contains("connection refused") || text.Contains("no such host") || text.Contains("socket"))
        {
            return ("network", "无法连接缓存服务", "请检查主机、端口、防火墙，并确认缓存服务已启动。");
        }
        return ("internal", "缓存连接失败", "请检查连接信息后重试；缓存不可用时系统无法登录。");
    }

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
                using var probe = BuildProbeSql(BuildDatabaseConnectionString(database, includeDatabase: true), DataType.Sqlite);
                await probe.Ado.ExecuteScalarAsync("SELECT 1", cancellationToken);
            }
            catch (Exception ex) when (ex is not InstallStepException)
            {
                var (category, message, advice) = ClassifyDatabaseError(ex);
                throw new InstallStepException(category, message, advice, ex);
            }
            return;
        }

        using var server = BuildProbeSql(BuildDatabaseConnectionString(database, includeDatabase: false), DataType.MySql);
        var exists = Convert.ToInt32(await server.Ado.ExecuteScalarAsync(
            "SELECT COUNT(1) FROM information_schema.SCHEMATA WHERE SCHEMA_NAME = @name",
            new { name = database.Database })) > 0;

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
            spec.Redis.Host,
            spec.Redis.Port,
            spec.Redis.Password,
            spec.Redis.Database);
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

    private static InstallConnectionState ToConnectionState(InstallSpec spec) => new()
    {
        DatabaseProvider = spec.Database.Provider,
        DatabaseHost = spec.Database.Host,
        DatabasePort = spec.Database.IsSqlite ? null : spec.Database.Port,
        DatabaseName = spec.Database.Database,
        DatabaseUserName = spec.Database.UserName,
        RedisHost = spec.Redis.Host,
        RedisPort = spec.Redis.Port,
        RedisDatabase = spec.Redis.Database
    };

    private static InstallConnectionVo? ToConnectionVo(InstallConnectionState? state)
        => state is null
            ? null
            : new InstallConnectionVo(state.DatabaseHost, state.DatabasePort, state.DatabaseName, state.DatabaseUserName,
                state.RedisHost, state.RedisPort, state.RedisDatabase, state.DatabaseProvider ?? "mysql");
}
