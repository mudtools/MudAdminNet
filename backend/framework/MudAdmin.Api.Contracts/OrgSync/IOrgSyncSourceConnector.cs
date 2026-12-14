namespace MudAdmin.Api.Contracts.OrgSync;

/// <summary>
/// 同步源连接参数（从 org_sync_source 解密后的只读快照）。
/// AppSecret 为敏感值：内存传递、随请求释放；禁止写入日志、异常消息与缓存键。
/// </summary>
public sealed record OrgSyncSourceConnection(
    long SourceId,
    string Provider,
    string AppKey,
    string? CorpId,
    string? AgentId,
    string AppSecret,
    string? RedirectUri);

/// <summary>
/// 同步源凭据只读端口（Contracts）：由 OrgSync 模块实现，供同步 Provider 与企业登录共用同一份凭据，
/// 避免 org_sync_source 与 justauth.type.* 双份 secret 漂移。
/// </summary>
public interface IOrgSyncSourceConnector
{
    /// <summary>
    /// 按完整 source（含 :syncSourceId 后缀）解析已启用的源连接参数；未命中或停用返回 null。
    /// </summary>
    Task<OrgSyncSourceConnection?> ResolveAsync(string source, CancellationToken ct = default);
}
