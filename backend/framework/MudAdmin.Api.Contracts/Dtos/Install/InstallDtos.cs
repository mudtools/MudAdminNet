namespace MudAdmin.Api.Contracts.Dtos.Install;

/// <summary>数据库连接配置（安装向导）。</summary>
public sealed class InstallDatabaseBo
{
    /// <summary>数据库类型：mysql（默认）/ sqlserver / postgresql / oracle / sqlite</summary>
    public string? Provider { get; set; }

    /// <summary>数据库主机（IP 或域名；SQLite 忽略）</summary>
    public string? Host { get; set; }

    /// <summary>端口，默认 3306（SQLite 忽略）</summary>
    public int? Port { get; set; }

    /// <summary>数据库名（SQLite 为数据库文件绝对路径）</summary>
    public string? Database { get; set; }

    /// <summary>用户名</summary>
    public string? UserName { get; set; }

    /// <summary>密码（仅用于连接，不落盘、不写日志）</summary>
    public string? Password { get; set; }

    /// <summary>数据库不存在时自动创建</summary>
    public bool AutoCreateDatabase { get; set; } = true;
}

/// <summary>缓存连接配置（安装向导）。</summary>
public sealed class InstallRedisBo
{
    /// <summary>缓存主机</summary>
    public string? Host { get; set; }

    /// <summary>端口，默认 6379</summary>
    public int? Port { get; set; }

    /// <summary>密码（可空）</summary>
    public string? Password { get; set; }

    /// <summary>数据库序号，默认 0</summary>
    public int? Database { get; set; }
}

/// <summary>超级管理员账号（安装向导）。</summary>
public sealed class InstallAdminBo
{
    /// <summary>登录用户名</summary>
    public string? UserName { get; set; }

    /// <summary>昵称</summary>
    public string? NickName { get; set; }

    /// <summary>登录密码</summary>
    public string? Password { get; set; }

    /// <summary>邮箱（可空）</summary>
    public string? Email { get; set; }
}

/// <summary>向量存储配置（安装向导第 2 步，PRD-22）。</summary>
public sealed class InstallVectorStoreBo
{
    /// <summary>提供程序：BuiltIn（默认）/ PgVector / Qdrant</summary>
    public string? Provider { get; set; }

    /// <summary>PgVector 连接串；留空时由主库连接派生</summary>
    public string? PgVectorConnectionString { get; set; }

    /// <summary>Qdrant 服务地址（http/https 绝对地址）</summary>
    public string? QdrantEndpoint { get; set; }

    /// <summary>Qdrant API Key（仅用于连接与写入部署配置，不落日志）</summary>
    public string? QdrantApiKey { get; set; }
}

/// <summary>执行安装请求。</summary>
public sealed class InstallExecuteBo
{
    /// <summary>数据库配置</summary>
    public InstallDatabaseBo? Database { get; set; }

    /// <summary>向量存储配置（可空，缺省按 BuiltIn 处理）</summary>
    public InstallVectorStoreBo? VectorStore { get; set; }

    /// <summary>缓存配置</summary>
    public InstallRedisBo? Redis { get; set; }

    /// <summary>管理员账号</summary>
    public InstallAdminBo? Admin { get; set; }

    /// <summary>用户已确认配置无误</summary>
    public bool Confirm { get; set; }

    /// <summary>
    /// 使用部署配置中已有的数据库与缓存连接执行初始化（忽略 <see cref="Database"/> / <see cref="Redis"/>）。
    /// 适用于运维已手工在 appsettings.json 或环境变量中填写连接串、数据库为空需要初始化的场景。
    /// </summary>
    public bool UseCurrentConfig { get; set; }

    /// <summary>
    /// 是否同时写入演示数据（演示部门/岗位/账号 test、test1、请假示例流程与示例单据规则）。
    /// 默认 false：生产安装不应带已知口令的演示账号与示例业务数据；装完可在「系统工具 → 模块数据」补装。
    /// </summary>
    public bool DemoData { get; set; }
}

/// <summary>安装令牌校验请求。</summary>
public sealed class InstallTokenBo
{
    /// <summary>一次性安装令牌</summary>
    public string? Token { get; set; }
}

/// <summary>安装步骤状态。</summary>
public sealed record InstallStepVo(string Key, string Name, string Status, string? Message, long? ElapsedMs);

/// <summary>安装失败信息（面向非技术客户，中文）。</summary>
public sealed record InstallErrorVo(string StepKey, string Category, string Message, string Advice);

/// <summary>只读连接配置展示（部署配置识别与托管模式使用，不含密码）。</summary>
public sealed record InstallConnectionVo(
    string? DatabaseHost,
    int? DatabasePort,
    string? DatabaseName,
    string? DatabaseUserName,
    string? RedisHost,
    int? RedisPort,
    int? RedisDatabase,
    string? DatabaseProvider);

/// <summary>安装状态。</summary>
public sealed record InstallStatusVo(
    string Status,
    string Mode,
    bool ConfigWritable,
    bool TokenRequired,
    bool TokenVerified,
    bool Locked,
    DateTimeOffset? LockedUntil,
    string? AdminUserName,
    string? Version,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    IReadOnlyList<InstallStepVo> Steps,
    InstallErrorVo? Error,
    bool RequiresRestart,
    string? RestartHint,
    InstallConnectionVo? CurrentConfig,
    bool CurrentConfigAvailable,
    bool DemoData = false,
    bool SecretsProvisioned = false,
    string? VectorStoreProvider = null);

/// <summary>连接测试结果。</summary>
public sealed record InstallTestResultVo(bool Success, string Message, string? Detail, string? Advice);

/// <summary>向量存储连通性测试请求（安装向导第 2 步）。</summary>
public sealed class InstallVectorTestBo
{
    /// <summary>
    /// 系统主库连接（可空；留空时回退到部署配置中的连接，用于托管部署只读场景）。
    /// PgVector 未单独填写连接串时按该主库派生目标库。
    /// </summary>
    public InstallDatabaseBo? Database { get; set; }

    /// <summary>待测试的向量存储配置；留空表示直接校验部署配置中的现网设置</summary>
    public InstallVectorStoreBo? VectorStore { get; set; }
}

/// <summary>向量存储探测结果（安装向导第 2 步）。</summary>
public sealed record InstallVectorTestResultVo(
    bool Success,
    string Message,
    string? Detail,
    string? Advice,
    string Provider,
    bool ExtensionDetected,
    string? ExtensionVersion);

/// <summary>环境预检项。</summary>
public sealed record InstallPrecheckItemVo(string Key, string Name, string Level, string Message);

/// <summary>环境预检结果。</summary>
public sealed record InstallPrecheckVo(
    string Mode,
    bool ConfigWritable,
    bool TokenRequired,
    bool TokenVerified,
    DateTimeOffset ServerTime,
    IReadOnlyList<InstallPrecheckItemVo> Items);
