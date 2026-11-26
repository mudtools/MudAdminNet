namespace MudAdmin.Api.Contracts.Directory;

/// <summary>
/// 客户端运行期策略（sys_client 的 access_path / ip_whitelist / status 投影）。
/// 只暴露标量投影，不泄漏系统聚合实体（表示层中间件消费）。
/// </summary>
public sealed record ClientPolicy(
    string ClientId,
    bool Enabled,
    IReadOnlyList<string> AccessPaths,
    IReadOnlyList<string> IpWhitelist)
{
    /// <summary>客户端显示名称（入口配置展示用）。</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>管理域或业务域。</summary>
    public string Domain { get; init; } = "admin";

    /// <summary>允许的授权类型。</summary>
    public IReadOnlyList<string> GrantTypes { get; init; } = ["password"];

    /// <summary>允许的设备类型。</summary>
    public string DeviceType { get; init; } = "pc";

    /// <summary>最低客户端版本。</summary>
    public string? MinClientVersion { get; init; }

    /// <summary>活跃超时（秒）。</summary>
    public int ActiveTimeout { get; init; } = 1800;

    /// <summary>固定超时（秒）。</summary>
    public int Timeout { get; init; } = 28800;
}

/// <summary>
/// 客户端策略只读端口（对应源 SecurityConfig 的 clientid 拦截器运行期校验：
/// accessPath 前缀匹配、ipWhitelist 白名单、status 停用即拒绝）。
/// 实现位于 Infrastructure（FreeSql + 短 TTL 缓存），表示层只依赖本契约。
/// </summary>
public interface IClientPolicyReader
{
    /// <summary>按 clientid（sys_client.client_id）取策略；不存在返回 null，由调用方拒绝访问。</summary>
    Task<ClientPolicy?> GetAsync(string clientId, CancellationToken ct = default);
}

/// <summary>客户端策略缓存失效端口；客户端写操作完成后必须调用，避免旧策略继续生效。</summary>
public interface IClientPolicyCacheInvalidator
{
    /// <summary>按 clientid 删除策略缓存。</summary>
    Task InvalidateAsync(string clientId, CancellationToken ct = default);
}
