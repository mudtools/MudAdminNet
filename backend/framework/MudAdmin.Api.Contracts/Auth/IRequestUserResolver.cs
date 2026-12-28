using MudAdmin.Api.Contracts.Context;

namespace MudAdmin.Api.Contracts.Auth;

/// <summary>
/// 认证期请求用户解析（JwtBearer OnTokenValidated 调用方）：
/// 按原始令牌加载会话并校正客户端标识；失败时 User 为 null 并给出原因。
/// </summary>
public interface IRequestUserResolver
{
    /// <summary>解析登录用户</summary>
    Task<RequestUserResult> ResolveAsync(RequestUserQuery query, CancellationToken ct = default);
}

/// <summary>解析入参：RawToken 为提取到的原始访问令牌，TokenClientId 为已验签 clientid 声明（可空）</summary>
public sealed record RequestUserQuery(string RawToken, string? TokenClientId);

/// <summary>解析结果：成功时 User 非空且 Failure 为 null；失败时相反</summary>
public sealed record RequestUserResult(LoginUser? User, RequestUserFailureReason? Failure);

/// <summary>失败原因（提示文案由表示层按原因映射）</summary>
public enum RequestUserFailureReason
{
    /// <summary>缓存不可用（未安装/连接中断），按认证失败处理而非抛异常</summary>
    SessionUnavailable,

    /// <summary>会话不存在（登出/被踢/过期）</summary>
    SessionMissing,

    /// <summary>令牌缺少 clientid 声明</summary>
    ClientIdInvalid,
}
