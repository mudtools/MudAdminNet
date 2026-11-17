using System.Collections;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace RuoYi.Application.Tool.Templates;

/// <summary>
/// 轻量模板渲染器（替代源端 velocity；零第三方依赖）：
/// 支持 <c>{{Path.To.Value}}</c> 取值与 <c>{{#each Path}}…{{this.Field}}…{{/each}}</c> 循环。
/// 选型说明：代码生成模板规模小（8 个产物、无复杂表达式），自研渲染器避免引入模板引擎依赖；
/// 若后续需要条件/过滤表达式，可在同端口下替换为 Scriban 实现而不影响调用方。
/// </summary>
public static partial class PlaceholderTemplateRenderer
{
    /// <summary>渲染模板（未知路径渲染为空串，与 velocity 静默行为一致）</summary>
    public static string Render(string template, object model)
    {
        var withLoops = RenderLoops(template, model);
        return PlaceholderRegex().Replace(withLoops, match =>
        {
            var value = Resolve(model, match.Groups[1].Value.Trim());
            return value?.ToString() ?? string.Empty;
        });
    }

    /// <summary>展开 {{#each Path}}…{{/each}}（支持嵌套一层以上的逐层递归）</summary>
    private static string RenderLoops(string template, object model)
    {
        var result = template;
        while (EachRegex().Match(result) is { Success: true } match)
        {
            var path = match.Groups[1].Value.Trim();
            var body = match.Groups[2].Value;
            var items = Resolve(model, path) as IEnumerable;

            var builder = new StringBuilder();
            if (items is not null)
            {
                foreach (var item in items)
                {
                    builder.Append(item is null
                        ? string.Empty
                        : PlaceholderRegex().Replace(body,
                            m => Resolve(item, m.Groups[1].Value.Trim())?.ToString() ?? string.Empty));
                }
            }

            result = string.Concat(result.AsSpan(0, match.Index), builder.ToString(),
                result.AsSpan(match.Index + match.Length));
        }
        return result;
    }

    /// <summary>按点路径取值（属性或字典键；找不到返回 null）</summary>
    private static object? Resolve(object? model, string path)
    {
        if (model is null || string.IsNullOrEmpty(path))
        {
            return model;
        }

        var current = model;
        var segments = path.Split('.', StringSplitOptions.RemoveEmptyEntries);
        // 循环体内 {{this.Field}} 的 this 指向当前元素本身
        if (segments.Length > 0 && string.Equals(segments[0], "this", StringComparison.OrdinalIgnoreCase))
        {
            segments = segments[1..];
        }

        foreach (var segment in segments)
        {
            if (current is null)
            {
                return null;
            }
            if (current is IDictionary<string, object?> dictionary)
            {
                dictionary.TryGetValue(segment, out current);
                continue;
            }

            var property = current.GetType().GetProperty(segment,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (property is null)
            {
                return null;
            }
            current = property.GetValue(current);
        }
        return current;
    }

    /// <summary>普通占位符 {{Model.Prop}}</summary>
    [GeneratedRegex(@"\{\{([^#/{}][^{}]*)\}\}")]
    private static partial Regex PlaceholderRegex();

    /// <summary>循环块 {{#each Model.Columns}}…{{/each}}（非贪婪，支持内部再次包含占位符）</summary>
    [GeneratedRegex(@"\{\{#each\s+([^}]+)\}\}(.*?)\{\{/each\}\}", RegexOptions.Singleline)]
    private static partial Regex EachRegex();
}
