namespace MudAdmin.Api.Contracts.Directory;

/// <summary>
/// 客户端运行期策略（sys_client 的 access_path / ip_whitelist / status 投影）。
/// 只暴露标量投影，不泄漏系统聚合实体（表示层中间件消费）。
/// </summary>
public sealed record ClientPolicy(
    string ClientId,
    bool Enabled,
    IReadOnlyList<string> AccessPaths,
    IReadOnlyList<string> IpWhitelist);

/// <summary>
/// 客户端策略只读端口（对应源 SecurityConfig 的 clientid 拦截器运行期校验：
/// accessPath 前缀匹配、ipWhitelist 白名单、status 停用即拒绝）。
/// 实现位于 Infrastructure（FreeSql + 短 TTL 缓存），表示层只依赖本契约。
/// </summary>
public interface IClientPolicyReader
{
    /// <summary>按 clientid（sys_client.client_id）取策略；不存在返回 null（不拦截）</summary>
    Task<ClientPolicy?> GetAsync(string clientId, CancellationToken ct = default);
}
