using System.Text.Json;

using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes;

/// <summary>JSON 值构造/解析工具（变量赋值归一化用）。</summary>
internal static class AiJsonValue
{
    /// <summary>按声明类型把渲染结果归一化为 JSON 元素。</summary>
    public static JsonElement FromTyped(string type, string rendered)
    {
        switch (type.ToLowerInvariant())
        {
            case "number":
                if (long.TryParse(rendered, out var integer))
                {
                    return JsonSerializer.SerializeToElement(integer, JsonDefaults.Web);
                }

                return JsonSerializer.SerializeToElement(double.Parse(rendered,
                    System.Globalization.CultureInfo.InvariantCulture), JsonDefaults.Web);

            case "boolean":
                return JsonSerializer.SerializeToElement(
                    bool.TryParse(rendered, out var flag) && flag, JsonDefaults.Web);

            case "json":
                return AiCanvasState.JsonElementParse(rendered);

            default:
                return JsonSerializer.SerializeToElement(rendered, JsonDefaults.Web);
        }
    }

    /// <summary>CLR 标量转 JSON 元素（sys 上下文注入用）。</summary>
    public static JsonElement FromScalar(object? value)
        => value switch
        {
            null => JsonSerializer.SerializeToElement((string?)null, JsonDefaults.Web),
            JsonElement element => element,
            _ => JsonSerializer.SerializeToElement(value, JsonDefaults.Web),
        };
}
