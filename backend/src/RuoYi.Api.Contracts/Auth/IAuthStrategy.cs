using RuoYi.Api.Contracts.Dtos;
using RuoYi.Api.Contracts.Models;

namespace RuoYi.Api.Contracts.Auth;

/// <summary>
/// 登录策略抽象（对应源 IAuthStrategy；实现在 Infrastructure，Application 按 grantType 路由）。
/// </summary>
public interface IAuthStrategy
{
    /// <summary>授权类型（小写，对应 LoginBody.grantType）</summary>
    string GrantType { get; }

    /// <summary>执行登录，返回令牌信息（LoginVo，snake_case 契约）</summary>
    Task<LoginVo> LoginAsync(LoginBody body, CancellationToken ct = default);
}

/// <summary>
/// 令牌服务抽象（对应 sa-token + JWT 会话层 §5.1）：
/// 签发 JWT（claims 对齐 sa-token），LoginUser 存 Redis 会话，会话存在性是踢人/顶线/续期/登出即时失效的唯一依据。
/// </summary>
public interface ITokenService
{
    /// <summary>创建 access token；同时把 LoginUser 写入 Redis 会话</summary>
    Task<string> CreateAccessTokenAsync(LoginUser user, string clientId, long expiresSeconds, CancellationToken ct = default);

    /// <summary>创建 refresh token（仅签发，refresh 流程自研）</summary>
    string CreateRefreshToken();

    /// <summary>按 token 加载会话（JwtBearer OnTokenValidated 调用；不存在即 401）</summary>
    Task<LoginUser?> LoadSessionAsync(string token, CancellationToken ct = default);

    /// <summary>保存会话（续期/更新权限）</summary>
    Task SaveSessionAsync(string token, LoginUser user, TimeSpan expiry, CancellationToken ct = default);

    /// <summary>删除会话（登出/踢人即时失效）</summary>
    Task RemoveSessionAsync(string token, CancellationToken ct = default);

    /// <summary>会话 Redis key（Authorization:login:token:{token}）</summary>
    string SessionKey(string token);
}