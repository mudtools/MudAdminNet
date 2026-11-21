using System.Net;
using Microsoft.AspNetCore.Diagnostics;
using RuoYi.SharedKernel.Constants;
using RuoYi.SharedKernel.Domain;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Api.Filters;

/// <summary>
/// 最外层异常处理（IExceptionHandler + UseExceptionHandler）：
/// 兜住 MVC 过滤器覆盖不到的阶段（中间件、路由、授权/资源过滤器），保证任何路径都返回统一 R 错误体。
/// MVC 内部的 action/result 阶段异常仍由 <see cref="GlobalExceptionFilter"/> 处理（避免重复写响应）。
/// </summary>
public sealed class GlobalExceptionHandler(IHostEnvironment env, ILogger<GlobalExceptionHandler> logger)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception,
        CancellationToken cancellationToken)
    {
        var (code, message) = exception switch
        {
            NotLoginException e => (HttpStatus.Unauthorized, e.Message),
            NotPermissionException e => (HttpStatus.Forbidden, e.Message),
            NotRoleException e => (HttpStatus.Forbidden, e.Message),
            DomainException e => (HttpStatus.Warn, e.Message),
            ServiceException e => (e.Code, e.Message),
            _ => (HttpStatus.Error,
                env.IsLocalOrDevelopment() ? $"{exception.Message}\n{exception.StackTrace}" : "系统异常，请联系管理员")
        };

        if (code >= HttpStatus.Error)
        {
            logger.LogError(exception, "请求处理异常：{Path}", httpContext.Request.Path);
        }
        else
        {
            logger.LogWarning("业务异常：{Path} {Code} {Message}", httpContext.Request.Path, code, message);
        }

        // 操作日志成败标记：与 GlobalExceptionFilter 同规则（中间件/授权阶段异常同样如实记失败）
        httpContext.Items[OperLogConstants.ErrorItemKey] = message;
        httpContext.Response.StatusCode = code == HttpStatus.Unauthorized
            ? (int)HttpStatusCode.Unauthorized
            : (int)HttpStatusCode.OK;
        httpContext.Response.ContentType = "application/json;charset=utf-8";
        await httpContext.Response.WriteAsJsonAsync(R<object?>.Fail(code, message), cancellationToken);
        return true;
    }
}
