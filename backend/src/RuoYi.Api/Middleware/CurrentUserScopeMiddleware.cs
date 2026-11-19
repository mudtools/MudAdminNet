using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Models;
using RuoYi.SharedKernel.Constants;

namespace RuoYi.Api.Middleware;

/// <summary>
/// 请求级当前用户作用域中间件：
/// 认证事件（OnTokenValidated）把 LoginUser 交接在 HttpContext.Items，本中间件在请求作用域起点
/// 写入 CurrentUserAmbient（AsyncLocal 向下流动，下游过滤器/AOP/持久化回调可读），请求结束清理。
/// 不在认证事件内直接写 AsyncLocal：异步方法内的写入不会上溯到调用方，下游管道读不到。
/// 必须位于认证/授权之后、防重复提交与操作日志之前。
/// </summary>
public sealed class CurrentUserScopeMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Items[TokenConstants.LOGIN_USER_KEY] is LoginUser user)
        {
            CurrentUserAmbient.Set(user);
        }

        try
        {
            await next(context);
        }
        finally
        {
            CurrentUserAmbient.Clear();
        }
    }
}

public static class CurrentUserScopeMiddlewareExtensions
{
    public static IApplicationBuilder UseRuoYiCurrentUserScope(this IApplicationBuilder app)
        => app.UseMiddleware<CurrentUserScopeMiddleware>();
}