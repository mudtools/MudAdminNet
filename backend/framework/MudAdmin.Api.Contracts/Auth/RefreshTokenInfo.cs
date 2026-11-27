namespace MudAdmin.Api.Contracts.Auth;

/// <summary>refresh_token 兑换记录（单次使用；登出/续期据此定位会话）</summary>
public sealed record RefreshTokenInfo(
    long UserId,
    string AccessToken,
    string ClientId,
    string? Domain = null,
    string? DeviceId = null,
    string? ClientVersion = null,
    long? AbsoluteExpireTime = null);
