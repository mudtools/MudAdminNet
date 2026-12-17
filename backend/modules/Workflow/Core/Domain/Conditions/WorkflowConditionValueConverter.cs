using System.Collections;
using System.Globalization;
using System.Text.Json;

namespace MudAdmin.Modules.Workflow.Domain.Conditions;

/// <summary>
/// 条件表达式隐式转换辅助：文本化、布尔判定、数值解析与求值入口。
/// 只放无状态转换，不承载语法解析与流程控制。
/// </summary>
internal static class WorkflowConditionValueConverter
{
    /// <summary>表达式支持的函数名（保存期白名单与共享清单锁定）</summary>
    internal static readonly HashSet<string> FunctionNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "upper", "lower", "trim", "length", "concat",
        "round", "abs", "min", "max", "sum", "dateDiff"
    };

    /// <summary>求值纯布尔表达式（${} / #{} 包裹按表达式求值）；空表达式返回 false。</summary>
    internal static bool EvaluateBoolean(string? expression, IReadOnlyDictionary<string, object?>? variables,
        IWorkflowSpelBeanResolver? beans)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return false;
        }
        return AsBool(ParseValue(WorkflowConditionTemplate.Unwrap(expression.Trim()), variables, beans));
    }

    internal static object? ParseValue(string expression, IReadOnlyDictionary<string, object?>? variables,
        IWorkflowSpelBeanResolver? beans)
        => new WorkflowConditionExpressionParser(expression, variables, beans).Parse().Raw;

    internal static string? Text(object? value) => value switch
    {
        null => null,
        JsonElement element => Text(WorkflowConditionTemplate.NormalizeJson(element)),
        IEnumerable enumerable when enumerable is not string
            => string.Join(',', enumerable.Cast<object?>().Select(item => Text(item))),
        string text => text,
        bool flag => flag ? "true" : "false",
        decimal number => number.ToString(CultureInfo.InvariantCulture),
        double number => number.ToString(CultureInfo.InvariantCulture),
        float number => number.ToString(CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()
    };

    internal static bool AsBool(object? value) => value switch
    {
        null => false,
        bool flag => flag,
        decimal number => number != 0,
        string text => !string.IsNullOrEmpty(text),
        IEnumerable enumerable when enumerable is not string => enumerable.Cast<object?>().Any(),
        _ => true
    };

    internal static bool TryNumber(object? value, out decimal number)
    {
        switch (value)
        {
            case decimal typed:
                number = typed;
                return true;
            case int typed:
                number = typed;
                return true;
            case long typed:
                number = typed;
                return true;
            case double typed:
                number = (decimal)typed;
                return true;
            case string text:
                return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out number);
            default:
                number = 0;
                return false;
        }
    }
}
