using System.Net;

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

using MudAdmin.Api.OperLog;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Api.Filters;

/// <summary>
/// 全局异常过滤器
/// 异常 → (code, msg) 由 <see cref="ExceptionResponseMapper"/> 单点映射（未登记异常回退 500「系统异常」）；
/// HTTP 状态码恒为 200，业务码放在 R.code；其中 401 场景额外回写 401 状态码便于前端拦截。
/// 成功响应由 Controller 显式返回 R&lt;T&gt;（不再隐式包装），因此 OpenAPI 文档与运行时一致。
/// </summary>
public sealed partial class GlobalExceptionFilter(ILogger<GlobalExceptionFilter> logger, IHostEnvironment env) : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        var exception = context.Exception;

        // 客户端断开（关闭页面/跳转/浏览器超时 abort）导致请求取消：不是服务端故障，
        // 响应也无法送达，按正常断开处理，避免把 TaskCanceledException 记成请求处理异常。
        if (ExceptionResponseMapper.IsClientAbort(exception, context.HttpContext))
        {
            OperLogOutcome.MarkClientAbort(context.HttpContext);
            Log.LogClientAborted(logger, context.HttpContext.Request.Path);
            context.ExceptionHandled = true;
            return;
        }

        var response = ExceptionResponseMapper.Map(exception, env);
        if (response.Code >= HttpStatus.Error)
        {
            Log.LogError1(logger, exception, context.HttpContext.Request.Path);
        }
        else
        {
            Log.LogWarning2(logger, context.HttpContext.Request.Path, response.Code, response.Message);
        }

        // 操作日志成败标记：HTTP 200 包装的业务异常经此交接给 OperLogMiddleware（异常标记优先判定）
        OperLogOutcome.MarkFailure(context.HttpContext, response.Message);
        context.Result = new ObjectResult(R.Fail(response.Code, response.Message, response.ErrorCode))
        {
            StatusCode = (int)HttpStatusCode.OK
        };
        context.ExceptionHandled = true;

        // 401：同步写入标准状态码，供前端请求拦截器触发重新登录
        if (response.Code == HttpStatus.Unauthorized)
        {
            context.HttpContext.Response.StatusCode = (int)HttpStatusCode.Unauthorized;
        }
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
