using System.Diagnostics;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Api.Middleware;

/// <summary>
/// HTTP 访问日志（Access Log）：每个业务请求在响应完成时输出一条 Information 摘要。
/// 业务异常被全局过滤器包装为 HTTP 200 时，凭 <see cref="OperLogConstants.ErrorItemKey"/> 标记识别失败原因；
/// 不缓存响应体，因此不影响 SSE 与文件下载，也不重复注入 TraceId（由全局 <c>TraceIdEnricher</c> 与输出模板负责）。
/// </summary>
public sealed partial class AccessLogMiddleware(RequestDelegate next, ILogger<AccessLogMiddleware> logger)
{
    private const int MaxErrorChars = 200;

    public async Task InvokeAsync(HttpContext context, IOptions<OssOptions> ossOptions)
    {
        if (ShouldSkip(context.Request.Path, ossOptions.Value.PublicBase))
        {
            await next(context);
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        // 下游未捕获异常冒泡到外层 UseExceptionHandler 时，此处状态尚未改写，预置 500 保证 finally 记录的是真实结果
        var statusCode = StatusCodes.Status500InternalServerError;
        string? error = null;
        try
        {
            await next(context);
            statusCode = context.Response.StatusCode;
            if (context.Items.TryGetValue(OperLogConstants.ErrorItemKey, out var marked))
            {
                error = marked as string;
            }
        }
        finally
        {
            stopwatch.Stop();
            WriteCompleted(context, statusCode, error, stopwatch.Elapsed.TotalMilliseconds);
        }
    }

    internal static bool ShouldSkip(PathString path, string? publicBase)
    {
        if (path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/openapi", StringComparison.OrdinalIgnoreCase)
            || path.StartsWithSegments("/scalar", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var prefix = publicBase?.TrimEnd('/');
        return !string.IsNullOrEmpty(prefix)
               && path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private void WriteCompleted(HttpContext context, int statusCode, string? error, double elapsedMs)
    {
        if (!logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        var username = context.Items.TryGetValue(TokenConstants.LoginUserKey, out var user)
            && user is LoginUser loginUser
            ? loginUser.Username
            : context.User?.Identity?.Name;
        var truncatedError = error is { Length: > MaxErrorChars } ? error[..MaxErrorChars] : error;
        var roundedElapsed = Math.Round(elapsedMs, 1);
        var clientIp = context.Connection.RemoteIpAddress?.ToString();
        Log.RequestCompleted(logger, context.Request.Method, context.Request.Path.Value, statusCode,
            roundedElapsed, clientIp, username, truncatedError);
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information,
            Message = "HTTP {Method} {Path} 状态码 {StatusCode} 耗时 {ElapsedMs}ms 客户端 {ClientIp} 用户 {Username} 业务错误 {Error}")]
        public static partial void RequestCompleted(ILogger logger, string method, string? path, int statusCode,
            double elapsedMs, string? clientIp, string? username, string? error);
    }
}

public static class AccessLogMiddlewareExtensions
{
    public static IApplicationBuilder UseMudAdminAccessLog(this IApplicationBuilder app)
        => app.UseMiddleware<AccessLogMiddleware>();
}
