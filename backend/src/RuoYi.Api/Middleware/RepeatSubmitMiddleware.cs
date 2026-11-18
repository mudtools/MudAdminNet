using System.Security.Cryptography;
using System.Text;

using Microsoft.AspNetCore.Mvc.Controllers;

using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Filters;
using RuoYi.SharedKernel.Constants;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Api.Middleware;

/// <summary>
/// 防重复提交中间件（对应源 @RepeatSubmit + RepeatSubmitInterceptor）：
/// 幂等键 = 路径 + 登录用户 + 请求体哈希；Redis SETNX 抢占成功才放行，失败直接返回业务错误体。
/// 仅对标注端点生效，且仅在已登录上下文下生效（匿名端点由各自的限流保护）。
/// </summary>
public sealed class RepeatSubmitMiddleware(RequestDelegate next)
{
    /// <summary>请求体参与哈希的上限（字节），超过只取前缀，避免大报文开销</summary>
    private const int MaxBodyBytes = 8192;

    public async Task InvokeAsync(HttpContext context, ICacheStore cache, ICurrentUser currentUser)
    {
        var attribute = ResolveAttribute(context);
        if (attribute is null || currentUser.UserId is not { } userId)
        {
            await next(context);
            return;
        }

        var body = await ReadBodyAsync(context);
        var key = CacheConstants.REPEAT_SUBMIT_KEY + Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes($"{userId}|{context.Request.Method}|{context.Request.Path}|{body}")));

        var acquired = await cache.SetIfNotExistsAsync(key, "1", TimeSpan.FromSeconds(attribute.IntervalSeconds));
        if (!acquired)
        {
            context.Response.StatusCode = 200; // 与源端一致：HTTP 200 + 业务码
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsJsonAsync(
                R<object?>.Fail(HttpStatus.ERROR, attribute.Message), context.RequestAborted);
            return;
        }

        await next(context);
    }

    /// <summary>取 Action 级标注，缺省回退 Controller 级</summary>
    private static RepeatSubmitAttribute? ResolveAttribute(HttpContext context)
    {
        var metadata = context.GetEndpoint()?.Metadata;
        if (metadata is null)
        {
            return null;
        }

        var actionLevel = metadata.GetMetadata<RepeatSubmitAttribute>();
        if (actionLevel is not null)
        {
            return actionLevel;
        }

        var descriptor = metadata.GetMetadata<ControllerActionDescriptor>();
        return descriptor?.MethodInfo.GetCustomAttributes(typeof(RepeatSubmitAttribute), false)
            .OfType<RepeatSubmitAttribute>()
            .FirstOrDefault()
               ?? descriptor?.ControllerTypeInfo.GetCustomAttributes(typeof(RepeatSubmitAttribute), true)
                   .OfType<RepeatSubmitAttribute>()
                   .FirstOrDefault();
    }

    /// <summary>读取请求体用于哈希（容量受限，读后复位以不影响后续绑定）</summary>
    private static async Task<string> ReadBodyAsync(HttpContext context)
    {
        if (context.Request.ContentLength is null or 0
            || context.Request.ContentType?.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase) == true)
        {
            return string.Empty;
        }

        try
        {
            context.Request.EnableBuffering(MaxBodyBytes);
            var buffer = new byte[MaxBodyBytes];
            var read = await context.Request.Body.ReadAsync(buffer, context.RequestAborted);
            context.Request.Body.Position = 0;
            return Convert.ToBase64String(buffer, 0, read);
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }
}
