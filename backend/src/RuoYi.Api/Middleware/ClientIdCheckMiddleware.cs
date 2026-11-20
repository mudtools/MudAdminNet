using RuoYi.Api.Contracts.Directory;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Api.Middleware;

/// <summary>
/// 客户端校验中间件（对应源 SecurityConfig 的 clientid 拦截器，docs §3.4 第 11 级）：
/// 1) 请求头/Query 的 clientid 必须与 token 声明一致（缺失时以 token 为准，兼容 SSE Query 传参）；
/// 2) 按 sys_client 运行期策略校验：停用即拒绝、IP 白名单、访问路径前缀（access_path）。
/// 只对已认证请求生效；策略读取失败时降级放行并告警（认证/会话校验已前置，不因目录库抖动拒绝全部请求）。
/// </summary>
public sealed class ClientIdCheckMiddleware(RequestDelegate next, ILogger<ClientIdCheckMiddleware> logger)
{
    /// <summary>
    /// 策略读取器依赖数据库，故意不放进方法签名：匿名请求（例如首次安装向导 /install/*）不应因
    /// 数据库尚未配置而无法访问，只有在确实需要按 clientid 校验时才解析。
    /// </summary>
    public async Task InvokeAsync(HttpContext context, IClientInfo clientInfo)
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            await next(context);
            return;
        }

        var tokenClientId = context.User.FindFirst(TokenConstants.CLIENT_ID_CLAIM)?.Value;
        if (string.IsNullOrEmpty(tokenClientId))
        {
            await next(context);
            return;
        }

        var headerClientId = context.Request.Headers[TokenConstants.CLIENT_ID].ToString();
        if (string.IsNullOrEmpty(headerClientId))
        {
            headerClientId = context.Request.Query[TokenConstants.CLIENT_ID].ToString();
        }

        if (!string.IsNullOrEmpty(headerClientId) && headerClientId != tokenClientId)
        {
            await RejectAsync(context, "非法请求，客户端id无效");
            return;
        }

        ClientPolicy? policy;
        try
        {
            var policyReader = context.RequestServices.GetRequiredService<IClientPolicyReader>();
            policy = await policyReader.GetAsync(tokenClientId, context.RequestAborted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "读取客户端策略失败，降级放行：clientid={ClientId}", tokenClientId);
            await next(context);
            return;
        }

        if (policy is null)
        {
            // 未登记的 clientid：登录侧已校验，运行期不额外拦截（保持与源端一致）
            await next(context);
            return;
        }

        if (!policy.Enabled)
        {
            await RejectAsync(context, "客户端已停用，请联系管理员");
            return;
        }

        var ip = ResolveClientIp(context, clientInfo);
        if (policy.IpWhitelist.Count > 0 && !ClientPolicyMatcher.MatchAnyIp(policy.IpWhitelist, ip))
        {
            logger.LogWarning("客户端 IP 不在白名单：clientid={ClientId} ip={Ip}", tokenClientId, ip);
            await RejectAsync(context, "非法请求，客户端IP不在白名单");
            return;
        }

        if (policy.AccessPaths.Count > 0 && !ClientPolicyMatcher.MatchAnyPath(policy.AccessPaths, context.Request.Path))
        {
            logger.LogWarning("客户端访问路径受限：clientid={ClientId} path={Path}", tokenClientId, context.Request.Path);
            await RejectAsync(context, "非法请求，客户端无该接口访问权限");
            return;
        }

        await next(context);
    }

    private static async Task RejectAsync(HttpContext context, string message)
    {
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsJsonAsync(R<object?>.Fail(HttpStatus.FORBIDDEN, message),
            context.RequestAborted);
    }

    private static string ResolveClientIp(HttpContext context, IClientInfo clientInfo)
    {
        var forwarded = context.Request.Headers["X-Forwarded-For"].ToString();
        if (!string.IsNullOrEmpty(forwarded))
        {
            var first = forwarded.Split(',', 2)[0].Trim();
            if (!string.IsNullOrEmpty(first))
            {
                return first;
            }
        }

        return clientInfo.Ip ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }
}
