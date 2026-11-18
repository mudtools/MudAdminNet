using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Auth;
using RuoYi.Api.Contracts.Caching;
using RuoYi.Application.Auth;
using RuoYi.SharedKernel.Constants;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Infrastructure.ReadModels.Auth;

/// <summary>
/// 第三方绑定跳转地址 Handler（读侧，对应源 GET /auth/binding/{source}，匿名入口）：
/// 签发一次性 state → 缓存 social_state:{state} → 按 justauth.type.{source} 配置拼接授权地址。
/// </summary>
public sealed class GetSocialBindingUrlQueryHandler(
    ISocialAuthProvider socialProvider,
    ICacheStore cache) : IQueryHandler<GetSocialBindingUrlQuery, string>
{
    // 对应源 AuthStateUtils.createState() + 前端 10 分钟窗口（源 JustAuth 默认 state 有效期）
    private static readonly TimeSpan StateExpiry = TimeSpan.FromMinutes(10);

    public async ValueTask<string> Handle(GetSocialBindingUrlQuery query, CancellationToken ct)
    {
        var source = query.Source?.Trim();
        if (string.IsNullOrEmpty(source))
        {
            throw new ServiceException("第三方登录来源不能为空");
        }

        var state = Guid.NewGuid().ToString("N");
        await cache.SetAsync(CacheConstants.SOCIAL_STATE_KEY + state, source, StateExpiry, ct);
        return socialProvider.GetAuthorizeUrl(source, state);
    }
}