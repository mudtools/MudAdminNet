using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Api.Serialization.Translation;

namespace MudAdmin.Api.Serialization;

/// <summary>
/// 标记端点跳过响应翻译回填。用于安装向导等必须在不配置数据库的情况下可用的端点，
/// 避免翻译服务（依赖 FreeSql）在请求管线中被提前实例化。
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class SkipResponseTranslationAttribute : Attribute;

/// <summary>
/// 翻译结果过滤器：在 JSON 写出前 await [Translation] 字段回填（批量取数，见 <see cref="TranslationWalker"/>）。
/// 覆盖 MVC 的 ObjectResult 与 JsonResult；序列化回调是同步的，不能在其中访问数据库。
/// 顺序：Action 返回 →（异常/包装）→ 本过滤器回填 → 序列化。
/// 注意：翻译服务依赖数据库，故不在构造期解析——否则数据库尚未配置时（首次安装向导）
/// 所有接口都会因构建 FreeSql 失败而 500；仅在响应确实存在 [Translation] 字段时才按需解析。
/// </summary>
public sealed class TranslationResultFilter(ILogger<TranslationResultFilter> logger)
    : IAsyncResultFilter
{
    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        if (context.ActionDescriptor.EndpointMetadata.OfType<SkipResponseTranslationAttribute>().Any())
        {
            await next();
            return;
        }

        var value = context.Result switch
        {
            ObjectResult { Value: not null } objectResult => objectResult.Value,
            JsonResult { Value: not null } jsonResult => jsonResult.Value,
            _ => null
        };

        if (value is not null)
        {
            await TranslationWalker.ApplyAsync(
                value,
                () => context.HttpContext.RequestServices.GetRequiredService<ITranslationService>(),
                logger,
                context.HttpContext.RequestAborted);
        }
        await next();
    }
}
