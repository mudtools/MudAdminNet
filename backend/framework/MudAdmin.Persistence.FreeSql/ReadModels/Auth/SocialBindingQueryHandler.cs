using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Application.Auth;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Auth;

/// <summary>
/// 第三方绑定跳转地址 Handler（读侧）
/// 签发一次性 state → 缓存 social_state:{state} → 按 justauth.type.{source} 配置拼接授权地址。
/// </summary>
public sealed class GetSocialBindingUrlQueryHandler(
    ISocialAuthProvider socialProvider,
    ICacheStore cache,
    IClientPolicyReader policies,
    IClientInfo clientInfo) : IQueryHandler<GetSocialBindingUrlQuery, string>
{
    private static readonly TimeSpan StateExpiry = TimeSpan.FromMinutes(10);

    public async ValueTask<string> Handle(GetSocialBindingUrlQuery query, CancellationToken cancellationToken)
    {
        var clientId = clientInfo.ClientId ?? string.Empty;
        var policy = ClientPolicyValidator.RequireEnabled(
            await policies.GetAsync(clientId, cancellationToken), clientId);
        ClientPolicyValidator.ValidateRequest(policy, clientInfo.Ip, clientInfo.RequestPath);

        var source = query.Source?.Trim();
        if (string.IsNullOrEmpty(source))
        {
            throw new ServiceException("第三方登录来源不能为空");
        }

        var state = Guid.NewGuid().ToString("N");
        await cache.SetAsync(CacheConstants.SocialStateKey + state, source, StateExpiry, cancellationToken);

        // 企业身份平台优先用同步源凭据（与扫码登录、通讯录同步共用一份 secret），未命中回退 justauth 配置
        var enterpriseUrl = await socialProvider.GetEnterpriseAuthorizeUrlAsync(source, state, cancellationToken);
        return enterpriseUrl ?? socialProvider.GetAuthorizeUrl(source, state);
    }
}