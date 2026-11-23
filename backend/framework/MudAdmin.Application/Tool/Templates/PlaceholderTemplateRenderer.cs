using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace MudAdmin.Application.Tool.Templates;

/// <summary>
/// 轻量模板渲染器（替代源端 velocity；零第三方依赖）：
/// 支持 <c>{{Path.To.Value}}</c> 取值、<c>{{#each Path}}…{{/each}}</c> 循环、
/// <c>{{#if Path}}…{{/if}}</c> / <c>{{#unless Path}}…{{/unless}}</c> 条件块（三者可嵌套）。
/// 选型说明：代码生成模板规模小、无复杂表达式，自研渲染器避免引入模板引擎依赖；
/// 若后续需要过滤/格式化表达式，可在同端口下替换为 Scriban 实现而不影响调用方。
/// </summary>
public static partial class PlaceholderTemplateRenderer
{
    /// <summary>渲染模板（未知路径渲染为空串，与 velocity 静默行为一致）</summary>
    public static string Render(string template, object model)
        => RenderWithModel(template, model);

    /// <summary>
    /// 展开块语法（each/if/unless，支持嵌套）后替换占位符。
    /// 每次只展开最外层第一个块，块内容与元素上下文递归展开，随后的占位符以「当前上下文」解析——
    /// 因此循环体内 <c>{{this.Field}}</c> 的 this 指向当前元素。
    /// </summary>
    private static string RenderWithModel(string template, object model)
    {
        var result = template;
        while (TryFindBlock(result, out var prefix, out var kind, out var path, out var body, out var suffix))
        {
            var expanded = kind switch
            {
                "each" => ExpandEach(body, model, path),
                "if" => IsTruthy(Resolve(model, path)) ? RenderWithModel(body, model) : string.Empty,
                "unless" => IsTruthy(Resolve(model, path)) ? string.Empty : RenderWithModel(body, model),
                _ => body
            };
            result = string.Concat(prefix, expanded, suffix);
        }

        return PlaceholderRegex().Replace(result, match =>
            Resolve(model, match.Groups[1].Value.Trim())?.ToString() ?? string.Empty);
    }

    /// <summary>
    /// 展开 {{#each Path}}…{{/each}}：对每个元素以元素自身为上下文递归渲染（
    /// 这样循环体内可再嵌套 if/each，且占位符 this.* 指向当前元素）。
    /// 上下文附带 @index/@first/@last 循环变量（参数列表尾逗号守卫等需要）。
    /// </summary>
    private static string ExpandEach(string body, object model, string path)
    {
        if (Resolve(model, path) is not IEnumerable items)
        {
            return string.Empty;
        }

        var elements = items.Cast<object?>().Where(i => i is not null).ToList();
        var builder = new StringBuilder();
        for (var i = 0; i < elements.Count; i++)
        {
            builder.Append(RenderWithModel(body, LoopContext(elements[i]!, i, elements.Count)));
        }

        return builder.ToString();
    }

    /// <summary>循环元素上下文：元素属性 + @index/@first/@last（Resolve 走字典分支）</summary>
    private static IDictionary<string, object?> LoopContext(object item, int index, int count)
    {
        var context = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["@index"] = index,
            ["@first"] = index == 0,
            ["@last"] = index == count - 1
        };
        foreach (var property in item.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            context[property.Name] = property.GetValue(item);
        }
        return context;
    }

    /// <summary>查找模板中第一个 {{#each|if|unless Path}}…{{/kind}} 块，返回块前后文本与内容。</summary>
    private static bool TryFindBlock(string template, out string prefix, out string kind, out string path,
        out string body, out string suffix)
    {
        var open = BlockOpenRegex().Match(template);
        if (!open.Success)
        {
            prefix = kind = path = body = suffix = string.Empty;
            return false;
        }

        kind = open.Groups[1].Value;
        path = open.Groups[2].Value.Trim();

        // 向后扫描配对结束标记（同类型块支持嵌套计数）
        var depth = 1;
        var index = open.Index + open.Length;
        while (depth > 0 && index < template.Length)
        {
            var nextOpen = BlockOpenRegex().Match(template, index);
            var nextClose = BlockCloseRegex().Match(template, index);
            if (nextClose.Success && (!nextOpen.Success || nextClose.Index < nextOpen.Index))
            {
                if (string.Equals(nextClose.Groups[1].Value, kind, StringComparison.Ordinal))
                {
                    depth--;
                    if (depth == 0)
                    {
                        prefix = template[..open.Index];
                        body = template[(open.Index + open.Length)..nextClose.Index];
                        suffix = template[(nextClose.Index + nextClose.Length)..];
                        return true;
                    }
                }

                index = nextClose.Index + nextClose.Length;
            }
            else if (nextOpen.Success)
            {
                if (string.Equals(nextOpen.Groups[1].Value, kind, StringComparison.Ordinal))
                {
                    depth++;
                }

                index = nextOpen.Index + nextOpen.Length;
            }
            else
            {
                break;
            }
        }

        prefix = kind = path = body = suffix = string.Empty;
        return false;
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

    /// <summary>条件求真值（null/空串/"false"/零值 → false）</summary>
    private static bool IsTruthy(object? value) => value switch
    {
        null => false,
        bool flag => flag,
        string text => !string.IsNullOrEmpty(text)
                       && !string.Equals(text, "0", StringComparison.Ordinal)
                       && !string.Equals(text, "false", StringComparison.OrdinalIgnoreCase),
        _ => Convert.ToDecimal(value, CultureInfo.InvariantCulture) != 0
    };

    /// <summary>普通占位符 {{Model.Prop}}</summary>
    [GeneratedRegex(@"\{\{([^#/{}][^{}]*)\}\}")]
    private static partial Regex PlaceholderRegex();

    /// <summary>循环/条件块开始 {{#each Path}} / {{#if Path}} / {{#unless Path}}</summary>
    [GeneratedRegex(@"\{\{#(each|if|unless)\s+([^}]+)\}\}")]
    private static partial Regex BlockOpenRegex();

    /// <summary>块结束 {{/each}} / {{/if}} / {{/unless}}</summary>
    [GeneratedRegex(@"\{\{/(each|if|unless)\}\}")]
    private static partial Regex BlockCloseRegex();
}