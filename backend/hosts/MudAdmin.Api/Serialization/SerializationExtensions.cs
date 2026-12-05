using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Serialization.Json;

namespace MudAdmin.Api.Serialization;

/// <summary>
/// JSON 序列化管线装配扩展（docs/需求说明-01-系统基础设施.md）：
/// 宿主在 AddControllers 之后调用 AddMudAdminJson()，将大数→字符串、日期格式、
/// 脱敏、翻译 Modifier 同时注入 HttpJson（模型绑定）与 MVC 输出序列化。
/// [Translation] 回填由 TranslationResultFilter（IAsyncResultFilter）在写出前 await 完成，见 TranslationWalker。
/// </summary>
public static class SerializationExtensions
{
    public static IServiceCollection AddMudAdminJson(this IServiceCollection services)
    {
        var pipeline = MudAdminJsonOptions.Create();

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
