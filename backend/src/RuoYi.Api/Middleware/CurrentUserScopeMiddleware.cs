using RuoYi.Infrastructure.Identity;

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
        try
        {
            await next(context);
        }
        finally
        {
            CurrentUserAccessor.Clear();
        }
    }
}

public static class CurrentUserScopeMiddlewareExtensions
{
    public static IApplicationBuilder UseRuoYiCurrentUserScope(this IApplicationBuilder app)
        => app.UseMiddleware<CurrentUserScopeMiddleware>();
}
