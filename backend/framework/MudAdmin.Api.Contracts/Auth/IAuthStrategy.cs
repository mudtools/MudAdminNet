using MudAdmin.Api.Contracts.Dtos.Auth;
using MudAdmin.Api.Contracts.Models;

namespace MudAdmin.Api.Contracts.Auth;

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
