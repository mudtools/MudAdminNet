using System.Net;
using Microsoft.AspNetCore.Diagnostics;
using MudAdmin.Api.OperLog;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Api.Filters;

/// <summary>
/// 最外层异常处理（IExceptionHandler + UseExceptionHandler）：
/// 兜住 MVC 过滤器覆盖不到的阶段（中间件、路由、授权/资源过滤器），保证任何路径都返回统一 R 错误体。
/// 异常 → 业务码/文案的唯一映射在 <see cref="ExceptionResponseMapper"/>；本类只负责日志分类与写响应。
/// MVC 内部的 action/result 阶段异常仍由 <see cref="GlobalExceptionFilter"/> 处理（避免重复写响应）。
/// </summary>
public sealed partial class GlobalExceptionHandler(IHostEnvironment env, ILogger<GlobalExceptionHandler> logger)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception,
        CancellationToken cancellationToken)
    {
        // 客户端断开导致请求取消：不是服务端故障，响应也无法送达，按正常断开处理。
        if (ExceptionResponseMapper.IsClientAbort(exception, httpContext))
        {
            OperLogOutcome.MarkClientAbort(httpContext);
            Log.LogClientAborted(logger, httpContext.Request.Path);
            return true;
        }

        var response = ExceptionResponseMapper.Map(exception, env);
        if (response.Code >= HttpStatus.Error)
        {
            Log.LogError1(logger, exception, httpContext.Request.Path);
        }
        else
        {
            Log.LogWarning2(logger, httpContext.Request.Path, response.Code, response.Message);
        }

        // 操作日志成败标记：与 GlobalExceptionFilter 同规则（中间件/授权阶段异常同样如实记失败）
        OperLogOutcome.MarkFailure(httpContext, response.Message);
        httpContext.Response.StatusCode = response.Code == HttpStatus.Unauthorized
            ? (int)HttpStatusCode.Unauthorized
            : (int)HttpStatusCode.OK;
        httpContext.Response.ContentType = "application/json;charset=utf-8";
        await httpContext.Response.WriteAsJsonAsync(R.Fail(response.Code, response.Message, response.ErrorCode),
            cancellationToken);
        return true;
    }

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
