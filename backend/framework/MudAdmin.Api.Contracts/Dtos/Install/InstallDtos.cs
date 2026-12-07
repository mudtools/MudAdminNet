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

/// <summary>执行安装请求。</summary>
public sealed class InstallExecuteBo
{
    /// <summary>数据库配置</summary>
    public InstallDatabaseBo? Database { get; set; }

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
    bool SecretsProvisioned = false);

/// <summary>连接测试结果。</summary>
public sealed record InstallTestResultVo(bool Success, string Message, string? Detail, string? Advice);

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
