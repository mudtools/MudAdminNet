using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using RuoYi.Api.Contracts.Context;
using RuoYi.Infrastructure.Serialization.Translation;

namespace RuoYi.Infrastructure.Identity;

/// <summary>
/// 请求上下文中间件（对应源端请求级 ThreadLocal 填充 + 清理）：
/// 1) 注入翻译服务到 TranslationScope（供 JSON 序列化期 [Translation] 回填）；
/// 2) 请求结束清理 CurrentUserContext（AsyncLocal 兜底，防跨请求串扰）。
/// 认证授权中间件之后再执行（保证 LoginUser 已填充）。
/// </summary>
public sealed class CurrentUserScopeMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        TranslationScope.Current = context.RequestServices.GetRequiredService<ITranslationService>();
        try
        {
            await next(context);
        }
        finally
        {
            TranslationScope.Current = null;
            CurrentUserContext.Clear();
        }
    }
}

public static class CurrentUserScopeMiddlewareExtensions
{
    public static IApplicationBuilder UseRuoYiCurrentUserScope(this IApplicationBuilder app)
        => app.UseMiddleware<CurrentUserScopeMiddleware>();
}