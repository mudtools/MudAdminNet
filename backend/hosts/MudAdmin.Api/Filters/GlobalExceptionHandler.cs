using System.Net;
using Microsoft.AspNetCore.Diagnostics;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Api.Filters;

/// <summary>
/// 最外层异常处理（IExceptionHandler + UseExceptionHandler）：
/// 兜住 MVC 过滤器覆盖不到的阶段（中间件、路由、授权/资源过滤器），保证任何路径都返回统一 R 错误体。
/// MVC 内部的 action/result 阶段异常仍由 <see cref="GlobalExceptionFilter"/> 处理（避免重复写响应）。
/// </summary>
public sealed partial class GlobalExceptionHandler(IHostEnvironment env, ILogger<GlobalExceptionHandler> logger)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception,
        CancellationToken cancellationToken)
    {
        // 客户端断开导致请求取消：不是服务端故障，响应也无法送达，按正常断开处理。
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            Log.LogClientAborted(logger, httpContext.Request.Path);
            return true;
        }

        var (code, message) = exception switch
        {
            NotLoginException e => (HttpStatus.Unauthorized, e.Message),
            NotPermissionException e => (HttpStatus.Forbidden, e.Message),
            NotRoleException e => (HttpStatus.Forbidden, e.Message),
            DomainException e => (HttpStatus.Warn, e.Message),
            ServiceException e => (e.Code, ResolveServiceMessage(e)),
            _ => (HttpStatus.Error,
                env.IsLocalOrDevelopment()
                    ? $"{exception.Message}\n{exception.StackTrace}"
                    : MessageUtils.Message("error.system"))
        };

        if (code >= HttpStatus.Error)
        {
            Log.LogError1(logger, exception, httpContext.Request.Path);
        }
        else
        {
            Log.LogWarning2(logger, httpContext.Request.Path, code, message);
        }

        // 操作日志成败标记：与 GlobalExceptionFilter 同规则（中间件/授权阶段异常同样如实记失败）
        httpContext.Items[OperLogConstants.ErrorItemKey] = message;
        httpContext.Response.StatusCode = code == HttpStatus.Unauthorized
            ? (int)HttpStatusCode.Unauthorized
            : (int)HttpStatusCode.OK;
        httpContext.Response.ContentType = "application/json;charset=utf-8";
        await httpContext.Response.WriteAsJsonAsync(R.Fail(code, message, exception is ServiceException service ? service.ErrorCode : null), cancellationToken);
        return true;
    }

    /// <summary>稳定错误码优先取资源词条，未登记时回退异常自带的中文消息。</summary>
    private static string ResolveServiceMessage(ServiceException exception)
        => string.IsNullOrEmpty(exception.ErrorCode)
            ? exception.Message
            : MessageUtils.Message($"error.{exception.ErrorCode}", exception.Message);

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "客户端已断开，请求处理取消：{Path}")]
        public static partial void LogClientAborted(ILogger logger, Microsoft.AspNetCore.Http.PathString path);

        [LoggerMessage(Level = LogLevel.Error, Message = "请求处理异常：{Path}")]
        public static partial void LogError1(ILogger logger, Exception exception, Microsoft.AspNetCore.Http.PathString path);

        [LoggerMessage(Level = LogLevel.Warning, Message = "业务异常：{Path} {Code} {Message}")]
        public static partial void LogWarning2(ILogger logger, Microsoft.AspNetCore.Http.PathString path, int code, string message);

    }
}
