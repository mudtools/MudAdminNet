using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using RuoYi.Infrastructure.Serialization.Json;

namespace RuoYi.Infrastructure.Serialization;

/// <summary>
/// JSON 序列化管线装配扩展（docs WP1.3）：
/// 宿主在 AddControllers 之后调用 AddRuoYiJson()，将大数→字符串、日期格式、
/// 脱敏、翻译 Modifier 同时注入 HttpJson（模型绑定）与 MVC 输出序列化。
/// 注意：翻译依赖 TranslationScope（由 Api 认证/翻译中间件按请求填充），见 Translation/TranslationScope。
/// </summary>
public static class SerializationExtensions
{
    public static IServiceCollection AddRuoYiJson(this IServiceCollection services)
    {
        var pipeline = RuoYiJsonOptions.Create();

        services.Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(o => Apply(o.SerializerOptions));
        services.Configure<Microsoft.AspNetCore.Mvc.JsonOptions>(o => Apply(o.JsonSerializerOptions));

        return services;

        void Apply(JsonSerializerOptions target)
        {
            target.PropertyNamingPolicy = pipeline.PropertyNamingPolicy;
            target.DictionaryKeyPolicy = pipeline.DictionaryKeyPolicy;
            target.DefaultIgnoreCondition = pipeline.DefaultIgnoreCondition;
            target.WriteIndented = pipeline.WriteIndented;
            foreach (var converter in pipeline.Converters)
            {
                target.Converters.Add(converter);
            }
            if (pipeline.TypeInfoResolver is not null)
            {
                target.TypeInfoResolver = pipeline.TypeInfoResolver;
            }
        }
    }
}