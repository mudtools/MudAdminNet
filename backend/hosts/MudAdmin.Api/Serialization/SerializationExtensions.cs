using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Filters;
using MudAdmin.Api.Serialization.Json;

namespace MudAdmin.Api.Serialization;

/// <summary>
/// JSON 序列化管线装配扩展（docs/需求说明-01-系统基础设施.md）：
/// 把表现层策略（大数→字符串、日期格式、脱敏）同时注入 HttpJson（模型绑定）与 MVC 输出序列化。
/// 直接对目标 options 就地应用（<see cref="MudAdminJsonOptions.Apply"/>），不再逐属性手抄；
/// [Translation] 回填由 TranslationResultFilter（IAsyncResultFilter）在写出前 await 完成。
/// </summary>
public static class SerializationExtensions
{
    public static IServiceCollection AddMudAdminJson(this IServiceCollection services)
    {
        services.Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(
            o => MudAdminJsonOptions.Apply(o.SerializerOptions));
        services.Configure<Microsoft.AspNetCore.Mvc.JsonOptions>(
            o => MudAdminJsonOptions.Apply(o.JsonSerializerOptions));

        return services;
    }
}
