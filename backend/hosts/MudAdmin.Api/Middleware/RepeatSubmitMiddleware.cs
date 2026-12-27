using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using Microsoft.AspNetCore.Mvc.Controllers;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.OperLog;
using MudAdmin.SharedKernel.Domain;

using MudAdmin.Api.Helpers;

namespace MudAdmin.Api.Middleware;

/// <summary>
/// 防重复提交中间件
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
        if (attribute.UseIdempotencyKey
            && !string.IsNullOrWhiteSpace(context.Request.Headers["Idempotency-Key"]))
        {
            await next(context);
            return;
        }

        var key = await CreateKeyAsync(context, userId);

        var acquired = await cache.SetIfNotExistsAsync(key, "1", TimeSpan.FromSeconds(attribute.IntervalSeconds));
        if (!acquired)
        {
            OperLogOutcome.MarkFailure(context, attribute.Message);
            context.Response.StatusCode = 200; // 与源端一致：HTTP 200 + 业务码
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsJsonAsync(
                R.Fail(HttpStatus.Error, attribute.Message), context.RequestAborted);
            return;
        }

        await next(context);
    }

    /// <summary>取 Action 级标注，缺省回退 Controller 级</summary>
    private static RepeatSubmitAttribute? ResolveAttribute(HttpContext context)
        => EndpointMetadata.Resolve<RepeatSubmitAttribute>(context);

    private static async Task<string> CreateKeyAsync(HttpContext context, long userId)
    {
        var prefix = string.Create(CultureInfo.InvariantCulture,
            $"{userId}|{context.Request.Method}|{context.Request.Path}|");
        var prefixBytes = Encoding.UTF8.GetBytes(prefix);
        if (context.Request.ContentLength is 0
            || context.Request.ContentType?.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase) == true)
        {
            return FinishKey(prefixBytes);
        }

        var capacity = (int)Math.Clamp(context.Request.ContentLength ?? 4096, 256, MaxBodyBytes);
        var buffer = ArrayPool<byte>.Shared.Rent(prefixBytes.Length + capacity);
        prefixBytes.CopyTo(buffer, 0);
        try
        {
            context.Request.EnableBuffering(MaxBodyBytes);
            var total = prefixBytes.Length;
            var bodyLimit = Math.Min(MaxBodyBytes, buffer.Length - total);
            while (total - prefixBytes.Length < bodyLimit)
            {
                var read = await context.Request.Body.ReadAsync(
                    buffer.AsMemory(total, bodyLimit - (total - prefixBytes.Length)), context.RequestAborted);
                if (read == 0)
                {
                    break;
                }

                total += read;
            }

            return FinishKey(buffer.AsSpan(0, total));
        }
        catch (Exception)
        {
            return FinishKey(prefixBytes);
        }
        finally
        {
            if (context.Request.Body.CanSeek)
            {
                context.Request.Body.Position = 0;
            }

            ArrayPool<byte>.Shared.Return(buffer);
        }

        static string FinishKey(ReadOnlySpan<byte> value)
            => CacheConstants.RepeatSubmitKey + Convert.ToHexString(SHA256.HashData(value));
    }
}
