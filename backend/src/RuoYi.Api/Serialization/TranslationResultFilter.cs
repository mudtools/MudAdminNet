using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

using RuoYi.Api.Contracts.Translation;
using RuoYi.Api.Serialization.Translation;

namespace RuoYi.Api.Serialization;

/// <summary>
/// 翻译结果过滤器：在 JSON 写出前 await [Translation] 字段回填。
/// 取代原先挂在 System.Text.Json OnSerializing 上的同步 <c>GetAwaiter().GetResult()</c> 实现
/// （序列化回调是同步的，无法 await，且会因同步阻塞拖慢请求线程）。
/// 顺序：Action 返回 → （异常/包装）→ 本过滤器回填 → 序列化。
/// </summary>
public sealed class TranslationResultFilter(ITranslationService translation) : IAsyncResultFilter
{
    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        if (context.Result is ObjectResult { Value: not null } objectResult)
        {
            await TranslationWalker.ApplyAsync(objectResult.Value, translation, context.HttpContext.RequestAborted);
        }
        await next();
    }
}
