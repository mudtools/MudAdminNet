using System.Globalization;

using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.Options;

using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.SharedKernel.Domain;
using RuoYi.SharedKernel.Options;

namespace RuoYi.Api.Middleware;

/// <summary>
/// 接口限流中间件（对应源 @RateLimiter 切面，docs §3.4 第 13 级）：
/// 从端点元数据读取 [RateLimit]，按分区维度（用户/IP/集群）用 Redis 固定窗口计数；
/// 超限返回 HTTP 200 + 业务错误体（与源端 ServiceException 一致）。
/// 位于授权之后，才能取到登录用户；未标注端点零开销直通。
/// 阈值 = 特性值（缺省取 RateLimit:Default*）× RateLimit:ScalePercent；RateLimit:Enabled=false 时全站跳过。
/// </summary>
public sealed partial class RateLimitMiddleware(RequestDelegate next, ILogger<RateLimitMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context, IRateLimiter rateLimiter, ICurrentUser currentUser,
        IClientInfo clientInfo, IOptionsMonitor<RateLimitOptions> optionsMonitor)
    {
        var attribute = ResolveAttribute(context);
        if (attribute is null)
        {
            await next(context);
            return;
        }

        var options = optionsMonitor.CurrentValue;
        if (!options.Enabled)
        {
            await next(context);
            return;
        }

        var partition = ResolvePartition(attribute.Partition, context, currentUser, clientInfo);
        var key = $"{CacheConstants.RateLimitKey}{context.Request.Path}:{partition}";
        var baseSeconds = attribute.Seconds > 0 ? attribute.Seconds : options.DefaultSeconds;
        var window = TimeSpan.FromSeconds(Math.Max(1, baseSeconds));
        var baseCount = attribute.Count > 0 ? attribute.Count : options.DefaultCount;
        var limit = Math.Max(1, (int)Math.Round(baseCount * options.ScalePercent / 100.0));

        var allowed = await rateLimiter.TryAcquireAsync(key, window, limit, context.RequestAborted);
        if (allowed)
        {
            await next(context);
            return;
        }

        Log.LogWarning1(logger, context.Request.Path, partition, limit, window.TotalSeconds);

        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsJsonAsync(
            R.Fail(HttpStatus.Error, attribute.Message), context.RequestAborted);
    }

    /// <summary>取 Action 级标注，缺省回退 Controller 级（源端方法优先于类）</summary>
    private static RateLimitAttribute? ResolveAttribute(HttpContext context)
    {
        var metadata = context.GetEndpoint()?.Metadata;
        if (metadata is null)
        {
            return null;
        }

        var actionLevel = metadata.GetMetadata<RateLimitAttribute>();
        if (actionLevel is not null)
        {
            return actionLevel;
        }

        var descriptor = metadata.GetMetadata<ControllerActionDescriptor>();
        return descriptor?.MethodInfo.GetCustomAttributes(typeof(RateLimitAttribute), false)
            .OfType<RateLimitAttribute>()
            .FirstOrDefault()
               ?? descriptor?.ControllerTypeInfo.GetCustomAttributes(typeof(RateLimitAttribute), true)
                   .OfType<RateLimitAttribute>()
                   .FirstOrDefault();
    }

    private static string ResolvePartition(RateLimitPartition partition, HttpContext context, ICurrentUser currentUser,
        IClientInfo clientInfo)
    {
        var ip = ResolveClientIp(context, clientInfo);
        var userId = currentUser.UserId?.ToString(CultureInfo.CurrentCulture);
        return partition switch
        {
            RateLimitPartition.Ip => ip,
            RateLimitPartition.User => userId ?? ip,
            RateLimitPartition.Cluster => "cluster",
            _ => userId ?? ip,
        };
    }

    /// <summary>
    /// 真实来源 IP 唯一来源是 Connection.RemoteIpAddress（反向代理场景由 ForwardedHeaders 中间件还原，
    /// 禁止手动解析 X-Forwarded-For：客户端可伪造首段打散限流分区，auth-security-remediation-plan P0）。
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
        [LoggerMessage(Level = LogLevel.Warning, Message = "限流触发：path={Path} partition={Partition} limit={Limit}/{Seconds}s")]
        public static partial void LogWarning1(ILogger logger, Microsoft.AspNetCore.Http.PathString path, string partition, int limit, double seconds);

    }
}
