using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.Json;

using MudAdmin.Modules.Workflow.Domain.Conditions;

namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 表达式求值（对应源 warm-flow <c>ExpressionUtil</c> + <c>condition/*Strategy</c> +
/// <c>warm-flow-plugin-modes-sb/SpelHelper</c>）：
/// ① 内置条件 DSL：<c>&lt;type&gt;@@&lt;变量&gt;|&lt;值&gt;</c>，type ∈ eq/ne/gt/ge/lt/le/like/notLike；
/// ② spel/snel/default 前缀：按基础布尔表达式求值（比较、逻辑、括号、字符串/数字/布尔字面量）；
/// ③ <c>#{@bean.method(...)}</c>：经 <see cref="IWorkflowSpelBeanResolver"/> 调用注册 Bean（源 SpEL BeanResolver）；
/// ④ <c>${变量}</c> 在办理人/监听器场景按变量取值（源 <c>DefaultHandlerStrategy</c>），
///    在条件/票签场景按表达式求值（源 <c>ConditionStrategyDefault</c>）。
/// 条件为空视为通过（源端空条件分支默认执行）；求值异常一律抛业务异常，避免静默走错分支。
/// </summary>
public static partial class WorkflowCondition
{
    /// <summary>求值条件；condition 为空返回 true</summary>
    public static bool Evaluate(string? condition, IReadOnlyDictionary<string, object?>? variables)
        => Evaluate(condition, variables, null);

    /// <summary>求值条件（带 SpEL Bean 解析器）；condition 为空返回 true</summary>
    public static bool Evaluate(string? condition, IReadOnlyDictionary<string, object?>? variables,
        IWorkflowSpelBeanResolver? beans)
    {
        if (string.IsNullOrWhiteSpace(condition))
        {
            return true;
        }

        var text = condition.Trim();
        var separator = text.IndexOf("@@", StringComparison.Ordinal);
        if (separator < 0)
        {
            // 无类型前缀：兼容手工书写的纯表达式（如 #leaveDays > 2）
            return EvaluateExpression(text, variables, beans);
        }

        var type = text[..separator].Trim();
        var body = text[(separator + 2)..].Trim();
        return type.ToLowerInvariant() switch
        {
            "condition-v1" => WorkflowConditionAst.Parse(text).Evaluate(variables),
            "eq" or "ne" or "like" or "notlike" or "gt" or "ge" or "lt" or "le"
                => CompareTyped(body, variables, type.ToLowerInvariant()),
            "spel" or "snel" or "default" => EvaluateExpression(body, variables, beans),
            _ => throw new DomainException($"不支持的条件表达式类型[{type}]")
        };
    }

    /// <summary>求值纯布尔表达式（票签表达式策略与无前缀条件复用）</summary>
    public static bool EvaluateExpression(string? expression, IReadOnlyDictionary<string, object?>? variables)
        => EvaluateExpression(expression, variables, null);

    /// <summary>求值纯布尔表达式（${} / #{} 包裹按表达式求值）</summary>
    public static bool EvaluateExpression(string? expression, IReadOnlyDictionary<string, object?>? variables,
        IWorkflowSpelBeanResolver? beans)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return false;
        }
        return AsBool(ParseValue(Unwrap(expression.Trim()), variables, beans));
    }

    /// <summary>
    /// 办理人/监听器表达式求值（模板语义，源 <c>HandlerStrategySpel</c> / <c>ListenerStrategySpel</c>）：
    /// <c>${变量}</c> 取变量值、<c>#{表达式}</c> 求表达式，多段模板拼接为字符串；
    /// 无包裹文本按表达式解析（纯数字/变量/Bean 调用）。
    /// </summary>
    public static object? EvaluateTemplate(string? expression, IReadOnlyDictionary<string, object?>? variables,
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
            return ParseValue(text[2..^1].Trim(), variables, beans);
        }
        if (text.Contains("${", StringComparison.Ordinal) || text.Contains("#{", StringComparison.Ordinal))
        {
            return EvaluateMixedTemplate(text, variables, beans);
        }
        return ParseValue(text, variables, beans);
    }

    /// <summary>
    /// 保存期语法校验（不要求变量存在，只校验是否落在受支持语法子集内）：
    /// 条件 DSL 的 <c>类型@@变量|值</c> 形态、spel/snel/default 与纯布尔表达式的词法与语法。
    /// 校验失败抛 <see cref="DomainException"/>，由设计器保存直接反馈给配置人。
    /// </summary>
    public static void Validate(string? condition)
    {
        if (string.IsNullOrWhiteSpace(condition))
        {
            return;
        }

        var text = condition.Trim();
        var separator = text.IndexOf("@@", StringComparison.Ordinal);
        if (separator < 0)
        {
            ValidateExpression(text);
            return;
        }

        var type = text[..separator].Trim();
        var body = text[(separator + 2)..].Trim();
        switch (type.ToLowerInvariant())
        {
            case "condition-v1":
                WorkflowConditionAst.Validate(text);
                return;
            case "eq" or "ne" or "like" or "notlike" or "gt" or "ge" or "lt" or "le":
                var (name, _) = SplitBody(body);
                if (!WorkflowConditionPath.TryParse(name.TrimStart('#', '$'), out _))
                {
                    throw new DomainException($"条件路径 [{name}] 非法");
                }
                return;
            case "spel" or "snel" or "default":
                ValidateExpression(body);
                return;
            default:
                throw new DomainException($"不支持的条件表达式类型[{type}]");
        }
    }

    /// <summary>复用运行期解析器提取静态校验信息，不执行 Bean 或访问外部来源。</summary>
    internal static WorkflowConditionExpressionAnalysis AnalyzeExpression(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            throw new DomainException("条件表达式不能为空");
        }
        var parser = new ExpressionParser(Unwrap(expression.Trim()), null, null, validateOnly: true);
        _ = parser.Parse();
        return new WorkflowConditionExpressionAnalysis(parser.References, parser.Operands, parser.Comparisons);
    }

    /// <summary>校验布尔表达式语法（无变量上下文，Bean 与比较只做语法解析不做求值）</summary>
    public static void ValidateExpression(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            throw new DomainException("条件表达式不能为空");
        }
        _ = new ExpressionParser(Unwrap(expression.Trim()), null, null, validateOnly: true).Parse();
    }

    /// <summary>
    /// 校验赋值模板语法（<see cref="EvaluateTemplate"/> 的保存期口径）：
    /// <c>${变量}</c>、<c>#{表达式}</c>、混合模板与纯表达式均需非空且语法合法。
    /// </summary>
    public static void ValidateTemplate(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            throw new DomainException("赋值表达式不能为空");
        }

        var text = expression.Trim();
        if (IsWrapped(text, "${") || IsWrapped(text, "#{"))
        {
            ValidateTemplateSegment(text[0], text[2..^1], text);
            return;
        }

        if (!text.Contains("${", StringComparison.Ordinal) && !text.Contains("#{", StringComparison.Ordinal))
        {
            ValidateExpression(text);
            return;
        }

        var index = 0;
        while (index < text.Length)
        {
            var current = text[index];
            if ((current == '#' || current == '$') && index + 1 < text.Length && text[index + 1] == '{')
            {
                var end = FindTemplateEnd(text, index + 2);
                if (end < 0)
                {
                    throw new DomainException($"表达式模板缺少右括号[{text}]");
                }
                ValidateTemplateSegment(current, text[(index + 2)..end], text);
                index = end + 1;
                continue;
            }
            index++;
        }
    }

    private static void ValidateTemplateSegment(char prefix, string inner, string expression)
    {
        var body = inner.Trim();
        if (body.Length == 0)
        {
            throw new DomainException($"表达式模板内容不能为空[{expression}]");
        }
        if (prefix == '#')
        {
            ValidateExpression(body);
        }
    }

    /// <summary>剥离 ${...} / #{...} 包裹（源端 default 策略即 ${flag == 5} 形式）</summary>
    public static string Unwrap(string expression)
    {
        var text = expression.Trim();
        return IsWrapped(text, "${") || IsWrapped(text, "#{") ? text[2..^1].Trim() : text;
    }

    /// <summary>
    /// 公式表达式求值（表单 calculate 复用同一 AST）：返回算术/字符串/布尔结果，
    /// 引用缺失的变量求值为 null，由调用方决定是否跳过。
    /// </summary>
    public static object? EvaluateValue(string? expression, IReadOnlyDictionary<string, object?>? variables,
        IWorkflowSpelBeanResolver? beans = null)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            throw new DomainException("公式表达式不能为空");
        }
        return ParseValue(Unwrap(expression.Trim()), variables, beans);
    }

    /// <summary>
    /// 提取表达式引用的变量名（函数名、字面量、Bean 调用与保留字除外），供公式引用/循环校验。
    /// </summary>
    public static IReadOnlySet<string> ExtractReferences(string? expression)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(expression))
        {
            return result;
        }
        CollectReferences(Unwrap(expression.Trim()), result);
        return result;
    }

    private static void CollectReferences(string expression, HashSet<string> result)
    {
        var tokens = ExpressionParser.Tokenize(expression);
        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (token.Kind == ExpressionParser.TokenKind.Template)
            {
                CollectReferences(token.Text[1..].Trim(), result);
                continue;
            }
            if (token.Kind != ExpressionParser.TokenKind.Identifier || token.Text.StartsWith('@'))
            {
                continue;
            }
            if (index + 1 < tokens.Count && tokens[index + 1].Kind == ExpressionParser.TokenKind.LeftParen)
            {
                continue; // 函数名
            }
            var name = token.Text.TrimStart('#', '$');
            if (name.Length > 0)
            {
                result.Add(name);
            }
        }
    }

    /// <summary>表达式支持的函数名（保存期白名单与共享清单锁定）</summary>
    public static IReadOnlySet<string> SupportedFunctions => FunctionNames;

    private static readonly HashSet<string> FunctionNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "upper", "lower", "trim", "length", "concat",
        "round", "abs", "min", "max", "sum", "dateDiff"
    };

    internal static string? Text(object? value) => value switch
    {
        null => null,
        JsonElement element => Text(NormalizeJson(element)),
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

    private static bool IsWrapped(string text, string prefix)
        => text.Length > prefix.Length + 1
           && text.StartsWith(prefix, StringComparison.Ordinal)
           && text.EndsWith('}');

    private static object? VariableValue(IReadOnlyDictionary<string, object?>? variables, string name)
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

    private static object? Normalize(object? value)
        => value is JsonElement element ? NormalizeJson(element) : value;

    private static object? NormalizeJson(JsonElement element)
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
                var end = FindTemplateEnd(text, index + 2);
                if (end < 0)
                {
                    throw new DomainException($"表达式模板缺少右括号[{text}]");
                }
                var inner = text[(index + 2)..end].Trim();
                var value = current == '$'
                    ? VariableValue(variables, inner)
                    : ParseValue(inner, variables, beans);
                builder.Append(Text(value) ?? string.Empty);
                index = end + 1;
                continue;
            }

            builder.Append(current);
            index++;
        }
        return builder.ToString();
    }

    /// <summary>定位模板段落结束的右花括号（跳过字符串字面量并计入嵌套花括号）</summary>
    private static int FindTemplateEnd(string text, int start)
    {
        var depth = 0;
        char quote = '\0';
        for (var index = start; index < text.Length; index++)
        {
            var current = text[index];
            if (quote != '\0')
            {
                if (current == quote)
                {
                    quote = '\0';
                }
                continue;
            }
            if (current is '\'' or '"')
            {
                quote = current;
                continue;
            }
            if (current == '{')
            {
                depth++;
                continue;
            }
            if (current != '}')
            {
                continue;
            }
            if (depth == 0)
            {
                return index;
            }
            depth--;
        }
        return -1;
    }

    private static bool AsBool(object? value) => value switch
    {
        null => false,
        bool flag => flag,
        decimal number => number != 0,
        string text => !string.IsNullOrEmpty(text),
        IEnumerable enumerable when enumerable is not string => enumerable.Cast<object?>().Any(),
        _ => true
    };

    private static bool CompareTyped(string body, IReadOnlyDictionary<string, object?>? variables, string conditionOperator)
    {
        var (name, expected) = SplitBody(body);
        var key = name.TrimStart('#', '$');
        if (!WorkflowConditionPath.TryParse(key, out var path))
        {
            return false;
        }
        if (string.Equals(path.Root, WorkflowConditionPath.FormDataRoot, StringComparison.Ordinal))
        {
            return path.TryResolve(variables, out var raw)
                   && WorkflowConditionValue.FromObject(raw).Compare(conditionOperator,
                       WorkflowConditionValue.ParseExpected(expected, WorkflowConditionValue.FromObject(raw)));
        }

        var actual = VariableText(variables, key);
        if (actual is null)
        {
            return false;
        }
        return conditionOperator switch
        {
            "eq" => string.Equals(actual, expected, StringComparison.Ordinal),
            "ne" => !string.Equals(actual, expected, StringComparison.Ordinal),
            "like" => actual.Contains(expected, StringComparison.Ordinal),
            "notlike" => !actual.Contains(expected, StringComparison.Ordinal),
            _ when TryNumber(actual, out var left) && TryNumber(expected, out var right)
                => conditionOperator switch
                {
                    "gt" => left > right,
                    "ge" => left >= right,
                    "lt" => left < right,
                    _ => left <= right
                },
            _ => false
        };
    }

    internal static string? VariableText(IReadOnlyDictionary<string, object?>? variables, string name)
    {
        var key = name.TrimStart('#', '$');
        return variables is not null && WorkflowConditionPath.TryParse(key, out var path)
               && path.Segments.Count == 0 && path.TryResolve(variables, out var value)
            ? Text(value)
            : null;
    }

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

    private static (string Name, string Value) SplitBody(string body)
    {
        var index = body.IndexOf('|');
        if (index < 0)
        {
            throw new DomainException($"条件表达式格式应为[变量|值]，实际为[{body}]");
        }
        return (body[..index].Trim(), body[(index + 1)..].Trim());
    }

    private static object? ParseValue(string expression, IReadOnlyDictionary<string, object?>? variables,
        IWorkflowSpelBeanResolver? beans)
        => new ExpressionParser(expression, variables, beans).Parse().Raw;

}
