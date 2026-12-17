using System.Text;
using System.Text.Json;

using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.Workflow.Domain.Conditions;

/// <summary>
/// 办理人/监听器赋值模板求值：<c>${变量}</c> 取变量值、<c>#{表达式}</c> 求表达式，多段混合拼接为字符串。
/// 同时承载变量读取后的归一化（JSON 元素还原为原始 CLR 值）。
/// </summary>
internal static class WorkflowConditionTemplate
{
    internal static object? EvaluateTemplate(string? expression, IReadOnlyDictionary<string, object?>? variables,
        IWorkflowSpelBeanResolver? beans = null)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return null;
        }

        var text = expression.Trim();
        if (IsWrapped(text, "${"))
        {
            return VariableValue(variables, text[2..^1].Trim());
        }
        if (IsWrapped(text, "#{"))
        {
            return WorkflowConditionValueConverter.ParseValue(text[2..^1].Trim(), variables, beans);
        }
        if (text.Contains("${", StringComparison.Ordinal) || text.Contains("#{", StringComparison.Ordinal))
        {
            return EvaluateMixedTemplate(text, variables, beans);
        }
        return WorkflowConditionValueConverter.ParseValue(text, variables, beans);
    }

    /// <summary>剥离 ${...} / #{...} 包裹（源端 default 策略即 ${flag == 5} 形式）</summary>
    internal static string Unwrap(string expression)
    {
        var text = expression.Trim();
        return IsWrapped(text, "${") || IsWrapped(text, "#{") ? text[2..^1].Trim() : text;
    }

    internal static bool IsWrapped(string text, string prefix)
        => text.Length > prefix.Length + 1
           && text.StartsWith(prefix, StringComparison.Ordinal)
           && text.EndsWith('}');

    internal static object? VariableValue(IReadOnlyDictionary<string, object?>? variables, string name)
    {
        var key = name.TrimStart('#', '$');
        if (variables is null || key.Length == 0)
        {
            return null;
        }
        return WorkflowConditionPath.TryParse(key, out var path) && path.TryResolve(variables, out var value)
            ? Normalize(value)
            : null;
    }

    internal static object? Normalize(object? value)
        => value is JsonElement element ? NormalizeJson(element) : value;

    internal static object? NormalizeJson(JsonElement element)
        => WorkflowConditionValue.FromJson(element).Raw;

    private static string EvaluateMixedTemplate(string text, IReadOnlyDictionary<string, object?>? variables,
        IWorkflowSpelBeanResolver? beans)
    {
        var builder = new StringBuilder(text.Length);
        var index = 0;
        while (index < text.Length)
        {
            var current = text[index];
            if ((current == '#' || current == '$') && index + 1 < text.Length && text[index + 1] == '{')
            {
                var end = WorkflowConditionExpressionLexer.FindTemplateEnd(text, index + 2);
                if (end < 0)
                {
                    throw new DomainException($"表达式模板缺少右括号[{text}]");
                }
                var inner = text[(index + 2)..end].Trim();
                var value = current == '$'
                    ? VariableValue(variables, inner)
                    : WorkflowConditionValueConverter.ParseValue(inner, variables, beans);
                builder.Append(WorkflowConditionValueConverter.Text(value) ?? string.Empty);
                index = end + 1;
                continue;
            }

            builder.Append(current);
            index++;
        }
        return builder.ToString();
    }
}
