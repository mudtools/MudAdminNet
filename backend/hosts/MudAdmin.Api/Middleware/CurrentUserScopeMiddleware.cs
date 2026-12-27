using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Api.Middleware;

/// <summary>
/// 请求级当前用户作用域中间件：
/// 认证事件（OnTokenValidated）把 LoginUser 交接在 HttpContext.Items，本中间件在请求作用域起点
/// 写入 CurrentUserAmbient（AsyncLocal 向下流动，下游过滤器/AOP/持久化回调可读），请求结束清理。
/// 不在认证事件内直接写 AsyncLocal：异步方法内的写入不会上溯到调用方，下游管道读不到。
/// 必须位于认证/授权之后、防重复提交之前；操作日志位于认证之前且从 Items 读取登录用户，不受本中间件清理影响。
/// </summary>
public sealed class CurrentUserScopeMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Items[TokenConstants.LoginUserKey] is LoginUser user)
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
    public static IApplicationBuilder UseMudAdminCurrentUserScope(this IApplicationBuilder app)
        => app.UseMiddleware<CurrentUserScopeMiddleware>();
}