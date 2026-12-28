using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Context;

namespace MudAdmin.Identity;

/// <summary>
/// 请求用户解析实现：clientid 声明存在性 → 会话加载 → 已验签声明覆盖会话快照。
/// 先判声明再加载会话：声明缺失不触达缓存，避免无效凭证探测会话存在性。
/// </summary>
public sealed partial class RequestUserResolver(
    ITokenService tokenService,
    ILogger<RequestUserResolver> logger) : IRequestUserResolver
{
    public async Task<RequestUserResult> ResolveAsync(RequestUserQuery query, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query.TokenClientId))
        {
            return new(null, RequestUserFailureReason.ClientIdInvalid);
        }

        LoginUser? user;
        try
        {
            user = await tokenService.LoadSessionAsync(query.RawToken, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 缓存不可用（未安装/连接中断/超时）：按认证失败处理，避免 500 与堆栈外泄
            Log.SessionCacheUnavailable(logger, ex);
            return new(null, RequestUserFailureReason.SessionUnavailable);
        }

        if (user is null)
        {
            return new(null, RequestUserFailureReason.SessionMissing);
        }

        // 已验签 claim 是客户端域的唯一真相源，覆盖会话旧快照并同步 ClientKey 重建约定
        user.ClientId = query.TokenClientId;
        user.ClientKey = query.TokenClientId;
        return new(user, null);
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "会话校验失败（缓存不可用），本次请求按未登录处理")]
        public static partial void SessionCacheUnavailable(ILogger logger, Exception exception);
    }
}
