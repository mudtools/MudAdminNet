using RuoYi.Api.Authentication;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Models;

namespace RuoYi.Api.Middleware;

/// <summary>
/// 请求上下文清理中间件（对应源端请求级 ThreadLocal 清理）：
/// 请求结束清理当前用户上下文（AsyncLocal），防止线程复用导致跨请求串扰。
/// 认证授权之后执行（保证 LoginUser 已填充）。
/// 注：翻译回填已改为结果过滤器内的显式异步调用，不再需要请求级作用域注入。
/// </summary>
public sealed class CurrentUserScopeMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        // JwtBearer 事件内的 AsyncLocal 赋值不会回流到调用方，故从请求级 Items 恢复当前用户环境值
        if (context.Items.TryGetValue(AuthenticationExtensions.LoginUserItemKey, out var loginUser)
            && loginUser is LoginUser user)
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
