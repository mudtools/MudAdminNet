using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.OrgSync;
using MudAdmin.Modules.OrgSync.Application.Ports;
using MudAdmin.Modules.OrgSync.Options;
using MudAdmin.Modules.OrgSync.Providers.WeCom;

namespace MudAdmin.Modules.OrgSync.Sso;

/// <summary>
/// 同步源凭据解析：按带源标识读取 org_sync_source（实体解密），供通讯录同步与企业登录共用同一份凭据。
/// 未配置或已停用返回 null，由调用方决定回退 justauth 兼容配置或直接拒绝。
/// </summary>
public sealed class OrgSyncSourceConnector(
    IOrgSyncSourceRepository sources,
    IOptions<OrgSyncOptions> options) : IOrgSyncSourceConnector
{
    public async Task<OrgSyncSourceConnection?> ResolveAsync(string source, CancellationToken ct = default)
    {
        var trimmed = source?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        var entity = await sources.GetBySourceAsync(trimmed, ct);
        if (entity is null || !entity.IsEnabled)
        {
            return null;
        }

        var provider = EnterpriseIdentitySupport.ProviderOf(trimmed);
        // 企微自建应用的 appId 即企业 CorpID（与通讯录 Provider 的 corpid 同源）；
        // agentid 官方可选，缺失不影响授权码换取，故不落库。
        var corpId = string.Equals(provider, WeComOrgSyncProvider.Code, StringComparison.OrdinalIgnoreCase)
            ? entity.AppId
            : null;

        return new OrgSyncSourceConnection(
            SourceId: entity.Id,
            Provider: provider,
            AppKey: entity.AppId,
            CorpId: corpId,
            AgentId: null,
            AppSecret: entity.AppSecret,
            RedirectUri: options.Value.SsoCallbackUrl);
    }
}
