using System.Reflection;

using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Directory;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Middleware;

/// <summary>
/// 客户端校验中间件（对应源 SecurityConfig 的 clientid 拦截器，docs §3.4 第 11 级）：
/// 1) clientid 必传（auth-security-remediation-plan S3）：已认证请求且 token 含 clientid claim 时，
///    header/Query 均缺失即拒绝（对齐源端"必传"语义，缺失即跳过会使一致性校验成为可选防线）；
///    请求头/Query 的 clientid 必须与 token 声明一致（SSE EventSource 走 Query 传参）；
/// 2) 按 sys_client 运行期策略校验：未登记或停用即拒绝，再校验 IP 白名单、访问路径前缀（access_path）。
/// 只对已认证请求生效；FailOpen 仅作用于策略读取异常（默认放行并告警），不得放行未知或停用客户端。
/// </summary>
public sealed partial class ClientIdCheckMiddleware(
    RequestDelegate next,
    ILogger<ClientIdCheckMiddleware> logger,
    IOptions<MudAdmin.Api.Pipeline.ClientCheckOptions> clientCheck)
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

        var tokenClientId = context.User.FindFirst(TokenConstants.ClientIdClaim)?.Value;
        if (string.IsNullOrEmpty(tokenClientId))
        {
            await next(context);
            return;
        }

        var headerClientId = context.Request.Headers[TokenConstants.ClientId].ToString();
        if (string.IsNullOrEmpty(headerClientId))
        {
            headerClientId = context.Request.Query[TokenConstants.ClientId].ToString();
        }

        // 必传强制（源端语义：缺失直接拒绝）。前端 alova 实例全局携带 ClientID header，
        // SSE EventSource 无法带自定义 header、走 Query 传参（src/utils/message.ts 已追加 clientid query）。
        if (string.IsNullOrEmpty(headerClientId))
        {
            await RejectAsync(context, "客户端id不能为空");
            return;
        }

        if (headerClientId != tokenClientId)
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
            // 策略读取失败按 ClientCheck:FailOpen 决定放行/拒绝（auth-security-remediation-plan S4.2）：
            // 默认放行（认证/会话校验已前置，不因目录库抖动拒绝全部请求）；
            // 配置了 IP 白名单的敏感 clientid 可设 false 收紧为 fail-closed。
            if (clientCheck.Value.FailOpen)
            {
                Log.LogWarning1(logger, ex, tokenClientId);
                await next(context);
                return;
            }

            Log.LogWarning2(logger, ex, tokenClientId);
            await RejectAsync(context, "客户端策略校验暂不可用，请稍后重试");
            return;
        }

        if (policy is null)
        {
            await RejectAsync(context, "客户端不存在或已停用");
            return;
        }

        if (!policy.Enabled)
        {
            await RejectAsync(context, "客户端已停用，请联系管理员");
            return;
        }

        var access = ResolveEndpointAccess(context);
        if (!access.Domains.Contains(policy.Domain) || !access.DeviceTypes.Contains(policy.DeviceType))
        {
            Log.LogWarning5(logger, tokenClientId, policy.Domain, policy.DeviceType, context.Request.Path);
            await RejectAsync(context, "非法请求，客户端域或设备类型不允许访问该接口");
            return;
        }

        var ip = ResolveClientIp(context, clientInfo);
        if (policy.IpWhitelist.Count > 0 && !ClientPolicyMatcher.MatchAnyIp(policy.IpWhitelist, ip))
        {
            Log.LogWarning3(logger, tokenClientId, ip);
            await RejectAsync(context, "非法请求，客户端IP不在白名单");
            return;
        }

        if (policy.AccessPaths.Count > 0 && !ClientPolicyMatcher.MatchAnyPath(policy.AccessPaths, context.Request.Path))
        {
            Log.LogWarning4(logger, tokenClientId, context.Request.Path);
            await RejectAsync(context, "非法请求，客户端无该接口访问权限");
            return;
        }

        await next(context);
    }

    private static ClientAccessAttribute ResolveEndpointAccess(HttpContext context)
    {
        var descriptor = context.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>();
        if (descriptor is null)
        {
            return new ClientAccessAttribute("admin", "pc");
        }

        // MVC 会合并控制器与操作特性；直接按来源反射，确保操作级放行/收紧覆盖控制器默认。
        return descriptor.MethodInfo.GetCustomAttribute<ClientAccessAttribute>(false)
               ?? descriptor.ControllerTypeInfo.GetCustomAttribute<ClientAccessAttribute>(true)
               ?? new ClientAccessAttribute("admin", "pc");
    }

    private static async Task RejectAsync(HttpContext context, string message)
    {
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsJsonAsync(R.Fail(HttpStatus.Forbidden, message),
            context.RequestAborted);
    }

    /// <summary>
    /// 真实客户端 IP 唯一来源是 Connection.RemoteIpAddress（反向代理场景由 ForwardedHeaders 中间件还原，
    /// 禁止手动解析 X-Forwarded-For：客户端可伪造首段命中 IP 白名单，auth-security-remediation-plan P0）。
    /// </summary>
    private static string ResolveClientIp(HttpContext context, IClientInfo clientInfo)
    {
        return context.Connection.RemoteIpAddress?.ToString()
               ?? clientInfo.Ip
               ?? "unknown";
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "读取客户端策略失败，降级放行：clientid={ClientId}")]
        public static partial void LogWarning1(ILogger logger, Exception exception, string clientId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "读取客户端策略失败，按 FailOpen=false 拒绝：clientid={ClientId}")]
        public static partial void LogWarning2(ILogger logger, Exception exception, string clientId);

        [LoggerMessage(Level = LogLevel.Warning, Message = "客户端 IP 不在白名单：clientid={ClientId} ip={Ip}")]
        public static partial void LogWarning3(ILogger logger, string clientId, string ip);

        [LoggerMessage(Level = LogLevel.Warning, Message = "客户端访问路径受限：clientid={ClientId} path={Path}")]
        public static partial void LogWarning4(ILogger logger, string clientId, Microsoft.AspNetCore.Http.PathString path);

        [LoggerMessage(Level = LogLevel.Warning, Message = "客户端域或设备不匹配：clientid={ClientId} domain={Domain} device={Device} path={Path}")]
        public static partial void LogWarning5(ILogger logger, string clientId, string domain, string device,
            Microsoft.AspNetCore.Http.PathString path);

    }
}
