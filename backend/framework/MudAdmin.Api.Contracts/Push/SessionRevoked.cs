namespace MudAdmin.Api.Contracts.Push;

/// <summary>会话撤销广播载荷（主题 session-revoked，逐令牌发布；camelCase JSON）</summary>
public sealed record SessionRevoked(long UserId, string Token);
