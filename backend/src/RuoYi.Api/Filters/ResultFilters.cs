using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using RuoYi.SharedKernel.Domain;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Api.Filters;

/// <summary>
/// 统一响应包装（对应源 GlobalResponseBodyAdvice）：把 Controller 返回值包成 R&lt;T&gt;。
/// 契约：{ "code":200, "msg":"操作成功", "data":... }；已是 R 的返回值原样返回。
/// </summary>
public sealed class ResultWrapperFilter : IActionFilter
{
    public void OnActionExecuting(ActionExecutingContext context)
    {
    }

    public void OnActionExecuted(ActionExecutedContext context)
    {
        if (context.Result is not ObjectResult objectResult || context.Exception is not null)
        {
            return;
        }

        var value = objectResult.Value;
        var valueType = value?.GetType();
        if (valueType is not null && valueType.IsGenericType && valueType.GetGenericTypeDefinition() == typeof(R<>))
        {
            return; // 已是 R<T>
        }

        objectResult.Value = R.Data(value);
        objectResult.StatusCode = (int)HttpStatusCode.OK;
    }
}

/// <summary>
/// 全局异常过滤器（对应源 GlobalExceptionHandler）：
/// ServiceException → 其 code（401/403/500…）与 msg；其余 → 500「系统异常」。
/// 与源端一致：HTTP 状态码恒为 200，业务码放在 R.code；其中 401 场景额外回写 401 状态码便于前端拦截。
/// </summary>
public sealed class GlobalExceptionFilter(ILogger<GlobalExceptionFilter> logger, IHostEnvironment env) : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        var exception = context.Exception;

        var (code, message) = exception switch
        {
            NotLoginException e => (HttpStatus.UNAUTHORIZED, e.Message),
            NotPermissionException e => (HttpStatus.FORBIDDEN, e.Message),
            ServiceException e => (e.Code, e.Message),
            _ => (HttpStatus.ERROR, env.IsDevelopment() ? $"{exception.Message}\n{exception.StackTrace}" : "系统异常，请联系管理员")
        };

        if (code >= HttpStatus.ERROR)
        {
            logger.LogError(exception, "请求处理异常：{Path}", context.HttpContext.Request.Path);
        }
        else
        {
            logger.LogWarning("业务异常：{Path} {Code} {Message}", context.HttpContext.Request.Path, code, message);
        }

        context.Result = new ObjectResult(R<object?>.Fail(code, message))
        {
            StatusCode = (int)HttpStatusCode.OK
        };
        context.ExceptionHandled = true;

        // 401：同步写入标准状态码，供前端请求拦截器触发重新登录
        if (code == HttpStatus.UNAUTHORIZED)
        {
            context.HttpContext.Response.StatusCode = (int)HttpStatusCode.Unauthorized;
        }
    }
}