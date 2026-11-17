using System.Text.Json.Serialization;

namespace RuoYi.Api.Contracts.Dtos;

/// <summary>
/// 登录成功后的令牌信息返回对象（对应源 LoginVo，snake_case 契约）。
/// </summary>
public class LoginVo
{
    /// <summary>授权令牌</summary>
    [JsonPropertyName("access_token")]
    public string? AccessToken { get; set; }

    /// <summary>刷新令牌</summary>
    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; set; }

    /// <summary>授权令牌 access_token 的有效期（秒）</summary>
    [JsonPropertyName("expire_in")]
    public long? ExpireIn { get; set; }

    /// <summary>刷新令牌 refresh_token 的有效期（秒）</summary>
    [JsonPropertyName("refresh_expire_in")]
    public long? RefreshExpireIn { get; set; }

    /// <summary>应用id</summary>
    [JsonPropertyName("client_id")]
    public string? ClientId { get; set; }

    /// <summary>令牌权限</summary>
    public string? Scope { get; set; }

    /// <summary>用户 openid</summary>
    public string? Openid { get; set; }
}

/// <summary>刷新令牌入参（POST /auth/refresh）</summary>
public class RefreshTokenBody
{
    /// <summary>刷新令牌</summary>
    [JsonPropertyName("refresh_token")]
    public string? RefreshToken { get; set; }
}

/// <summary>用户信息返回（getInfo 响应 data：user/roles/permissions）</summary>
public class UserInfoVo
{
    /// <summary>用户信息</summary>
    public object? User { get; set; }

    /// <summary>角色权限（roleKey 集合）</summary>
    public ICollection<string> Roles { get; set; } = [];

    /// <summary>菜单权限（perms 集合）</summary>
    public ICollection<string> Permissions { get; set; } = [];
}

/// <summary>客户端 DTO（对应 SysClientVo）</summary>
public sealed record SysClientVo(
    long Id,
    string? ClientId,
    string? ClientKey,
    string? ClientSecret,
    string? GrantType,
    string? DeviceType,
    string? AccessPath,
    string? IpWhitelist,
    int? ActiveTimeout,
    int? Timeout,
    string? Status);