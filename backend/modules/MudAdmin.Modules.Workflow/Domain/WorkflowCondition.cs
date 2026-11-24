using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.Json;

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
public static class WorkflowCondition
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
            "eq" => CompareText(body, variables, static (left, right) => string.Equals(left, right, StringComparison.Ordinal)),
            "ne" => CompareText(body, variables, static (left, right) => !string.Equals(left, right, StringComparison.Ordinal)),
            "like" => CompareText(body, variables, static (left, right) => left.Contains(right, StringComparison.Ordinal)),
            "notlike" => CompareText(body, variables, static (left, right) => !left.Contains(right, StringComparison.Ordinal)),
            "gt" => CompareNumber(body, variables, static result => result > 0),
            "ge" => CompareNumber(body, variables, static result => result >= 0),
            "lt" => CompareNumber(body, variables, static result => result < 0),
            "le" => CompareNumber(body, variables, static result => result <= 0),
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
            case "eq" or "ne" or "like" or "notlike" or "gt" or "ge" or "lt" or "le":
                if (!body.Contains('|', StringComparison.Ordinal))
                {
                    throw new DomainException($"条件表达式格式应为[变量|值]，实际为[{body}]");
                }
                return;
            case "spel" or "snel" or "default":
                ValidateExpression(body);
                return;
            default:
                throw new DomainException($"不支持的条件表达式类型[{type}]");
        }
    }

    /// <summary>校验布尔表达式语法（无变量上下文，Bean 与比较只做语法解析不做求值）</summary>
    public static void ValidateExpression(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return;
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

    /// <summary>变量取值（用于 DSL 的右值比较；数字按不变文化输出）</summary>
    internal static string? VariableText(IReadOnlyDictionary<string, object?>? variables, string name)
    {
        if (variables is null)
        {
            return null;
        }

        if (variables.TryGetValue(name, out var value))
        {
            return Text(value);
        }
        // 兼容 #var / $var 写法
        var trimmed = name.TrimStart('#', '$');
        return variables.TryGetValue(trimmed, out value) ? Text(value) : null;
    }

    internal static string? Text(object? value) => value switch
    {
        null => null,
        JsonElement element => Text(NormalizeJson(element)),
        IEnumerable enumerable when enumerable is not string
            => string.Join(',', enumerable.Cast<object?>().Select(item => Text(item))),
        string text => text,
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
        if (variables.TryGetValue(key, out var value))
        {
            return Normalize(value);
        }
        foreach (var (candidate, item) in variables)
        {
            if (string.Equals(candidate.TrimStart('#', '$'), key, StringComparison.OrdinalIgnoreCase))
            {
                return Normalize(item);
            }
        }
        return null;
    }

    private static object? Normalize(object? value)
        => value is JsonElement element ? NormalizeJson(element) : value;

    private static object? NormalizeJson(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number => element.GetDecimal(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Null => null,
        _ => element.GetRawText()
    };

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

    private static bool CompareText(string body, IReadOnlyDictionary<string, object?>? variables,
        Func<string, string, bool> predicate)
    {
        var (name, expected) = SplitBody(body);
        var actual = VariableText(variables, name);
        return actual is not null && predicate(actual, expected);
    }

    private static bool CompareNumber(string body, IReadOnlyDictionary<string, object?>? variables,
        Func<int, bool> predicate)
    {
        var (name, expected) = SplitBody(body);
        var actual = VariableText(variables, name);
        if (actual is null
            || !decimal.TryParse(actual, NumberStyles.Any, CultureInfo.InvariantCulture, out var left)
            || !decimal.TryParse(expected, NumberStyles.Any, CultureInfo.InvariantCulture, out var right))
        {
            return false;
        }
        return predicate(left.CompareTo(right));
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

    /// <summary>
    /// 基础表达式解析（spel/snel/default 前缀、票签表达式、办理人/监听器 Bean 调用的兜底实现）。
    /// 支持：== != &gt; &gt;= &lt; &lt;= &amp;&amp; || ! 括号、变量（#v/$v/裸标识符）、
    /// 数字/字符串/布尔/null 字面量，以及 <c>@bean.method(args)</c>（源 SpEL BeanResolver）。
    /// <c>||</c> / <c>&amp;&amp;</c> 与 SpEL 一致采用短路求值：左侧已决定结果时右侧只做语法解析不求值。
    /// </summary>
    private struct ExpressionParser(string expression, IReadOnlyDictionary<string, object?>? variables,
        IWorkflowSpelBeanResolver? beans, bool validateOnly = false)
    {
        private readonly List<Token> _tokens = Tokenize(expression);
        private readonly IReadOnlyDictionary<string, object?>? _variables = variables;
        private readonly IWorkflowSpelBeanResolver? _beans = beans;
        private readonly bool _validateOnly = validateOnly;
        private int _position = 0;

        /// <summary>当前是否处于"只校验语法、不求值"的上下文（保存期校验或短路右侧）</summary>
        private bool Suppressed { get; set; } = validateOnly;

        /// <summary>解析整条表达式并要求消费完全部词法单元</summary>
        public Value Parse()
        {
            var value = ParseOr();
            if (Current.Kind != TokenKind.End)
            {
                throw new DomainException($"条件表达式存在多余内容[{Current.Text}]");
            }
            return value;
        }

        public Value ParseOr()
        {
            var left = ParseAnd();
            while (Match(TokenKind.Or))
            {
                var determined = left.AsBool();
                var right = ParseAnd(suppressEvaluation: determined);
                left = new Value(determined || right.AsBool());
            }
            return left;
        }

        private Value ParseAnd(bool suppressEvaluation = false)
        {
            var previous = Suppressed;
            Suppressed = previous || suppressEvaluation;
            try
            {
                var left = ParseUnary();
                while (Match(TokenKind.And))
                {
                    var determined = !left.AsBool();
                    var right = ParseUnary(determined);
                    left = new Value(left.AsBool() && right.AsBool());
                }
                return left;
            }
            finally
            {
                Suppressed = previous;
            }
        }

        private Value ParseUnary(bool suppressEvaluation = false)
        {
            var previous = Suppressed;
            Suppressed = previous || suppressEvaluation;
            try
            {
                if (Match(TokenKind.Not))
                {
                    return new Value(!ParseUnary().AsBool());
                }
                return ParseComparison();
            }
            finally
            {
                Suppressed = previous;
            }
        }

        private Value ParseComparison()
        {
            var left = ParseAdditive();
            if (Current.Kind is not (TokenKind.Equal or TokenKind.NotEqual or TokenKind.Greater
                or TokenKind.GreaterOrEqual or TokenKind.Less or TokenKind.LessOrEqual))
            {
                return left;
            }

            var op = Next().Kind;
            var right = ParseAdditive();
            return new Value(Compare(op, left, right));
        }

        /// <summary>加减（规则集赋值/票签表达式复用；字符串参与 + 时按拼接处理）</summary>
        private Value ParseAdditive()
        {
            var left = ParseMultiplicative();
            while (Current.Kind is TokenKind.Plus or TokenKind.Minus)
            {
                var op = Next().Kind;
                var right = ParseMultiplicative();
                left = new Value(Arithmetic(op, left, right));
            }
            return left;
        }

        /// <summary>乘除取余</summary>
        private Value ParseMultiplicative()
        {
            var left = ParsePrimary();
            while (Current.Kind is TokenKind.Star or TokenKind.Slash or TokenKind.Percent)
            {
                var op = Next().Kind;
                var right = ParsePrimary();
                left = new Value(Arithmetic(op, left, right));
            }
            return left;
        }

        private object? Arithmetic(TokenKind op, Value left, Value right)
        {
            if (Suppressed)
            {
                return 0m;
            }
            if (op == TokenKind.Plus && (left.Raw is string || right.Raw is string))
            {
                return string.Concat(Text(left.Raw), Text(right.Raw));
            }
            if (!TryNumber(left.Raw, out var leftNumber) || !TryNumber(right.Raw, out var rightNumber))
            {
                throw new DomainException("算术运算两侧必须为数字");
            }
            return op switch
            {
                TokenKind.Plus => leftNumber + rightNumber,
                TokenKind.Minus => leftNumber - rightNumber,
                TokenKind.Star => leftNumber * rightNumber,
                TokenKind.Slash when rightNumber == 0 => throw new DomainException("算术表达式不能除以零"),
                TokenKind.Slash => leftNumber / rightNumber,
                _ when rightNumber == 0 => throw new DomainException("算术表达式不能对零取余"),
                _ => leftNumber % rightNumber
            };
        }

        private Value ParsePrimary()
        {
            if (Match(TokenKind.LeftParen))
            {
                var value = ParseOr();
                Expect(TokenKind.RightParen);
                return value;
            }

            var token = Next();
            return token.Kind switch
            {
                TokenKind.Number => new Value(decimal.Parse(token.Text, CultureInfo.InvariantCulture)),
                TokenKind.String => new Value(token.Text),
                TokenKind.True => new Value(true),
                TokenKind.False => new Value(false),
                TokenKind.Null => new Value(null),
                TokenKind.Identifier => new Value(ResolveIdentifier(token.Text)),
                TokenKind.Template => new Value(EvaluateTemplateToken(token.Text)),
                _ => throw new DomainException($"条件表达式无法解析[{token.Text}]")
            };
        }

        /// <summary>解析表达式内的 #{...}/ ${...} 段落（对应源 SpEL TemplateParserContext）</summary>
        private object? EvaluateTemplateToken(string token)
        {
            if (Suppressed)
            {
                return null;
            }
            var prefix = token[0];
            var inner = token[1..].Trim();
            return prefix == '$'
                ? VariableValue(_variables, inner)
                : ParseValue(inner, _variables, _beans);
        }

        /// <summary>标识符求值：@ 开头为 Bean 调用，后接括号为内置函数，其余为流程变量</summary>
        private object? ResolveIdentifier(string text)
            => text.StartsWith('@') ? InvokeBean(text)
                : Current.Kind == TokenKind.LeftParen ? InvokeFunction(text)
                : Lookup(text);

        /// <summary>
        /// 内置函数：字符串 upper/lower/trim/length/concat，数值 round/abs/min/max/sum，
        /// 日期差 dateDiff（保存期同样校验名称、参数个数与语法）。
        /// </summary>
        private object? InvokeFunction(string text)
        {
            var name = text.Trim();
            if (!FunctionNames.Contains(name))
            {
                throw new DomainException($"不支持的函数[{text}]");
            }

            var arguments = new List<object?>();
            Expect(TokenKind.LeftParen);
            if (!Match(TokenKind.RightParen))
            {
                do
                {
                    arguments.Add(ParseOr().Raw);
                }
                while (Match(TokenKind.Comma));
                Expect(TokenKind.RightParen);
            }

            var key = name.ToLowerInvariant();
            ValidateArgumentCount(key, text, arguments.Count);
            if (Suppressed)
            {
                return null;
            }

            var first = arguments.Count > 0 ? Text(arguments[0]) ?? string.Empty : string.Empty;
            return key switch
            {
                "concat" => string.Concat(arguments.Select(argument => Text(argument) ?? string.Empty)),
                "length" => (decimal)first.Length,
                "trim" => first.Trim(),
                "upper" => first.ToUpperInvariant(),
                "lower" => first.ToLowerInvariant(),
                "round" => Round(arguments, text),
                "abs" => Math.Abs(NumberOf(arguments[0], text)),
                "min" => arguments.Select(argument => NumberOf(argument, text)).Min(),
                "max" => arguments.Select(argument => NumberOf(argument, text)).Max(),
                "sum" => arguments.Select(argument => NumberOf(argument, text)).Sum(),
                _ => DateDifference(arguments, text)
            };
        }

        private static void ValidateArgumentCount(string name, string text, int count)
        {
            var valid = name switch
            {
                "concat" => true,
                "upper" or "lower" or "trim" or "length" or "abs" => count == 1,
                "round" => count is 1 or 2,
                "min" or "max" => count >= 2,
                "sum" => count >= 1,
                _ => count is 2 or 3
            };
            if (!valid)
            {
                throw new DomainException($"函数[{text}]的参数个数不正确");
            }
        }

        private static decimal NumberOf(object? value, string text)
            => TryNumber(value, out var number)
                ? number
                : throw new DomainException($"函数[{text}]的参数必须为数字");

        private static decimal Round(List<object?> arguments, string text)
        {
            var value = NumberOf(arguments[0], text);
            var digits = arguments.Count > 1 ? (int)NumberOf(arguments[1], text) : 0;
            if (digits is < 0 or > 28)
            {
                throw new DomainException($"函数[{text}]的小数位数必须在 0~28 之间");
            }
            return Math.Round(value, digits, MidpointRounding.AwayFromZero);
        }

        private static decimal DateDifference(List<object?> arguments, string text)
        {
            var left = ReadDate(arguments[0], text);
            var right = ReadDate(arguments[1], text);
            var unit = arguments.Count > 2 ? Text(arguments[2])?.Trim().ToLowerInvariant() : "day";
            var span = right - left;
            return unit switch
            {
                "day" => (decimal)span.TotalDays,
                "hour" => (decimal)span.TotalHours,
                "minute" => (decimal)span.TotalMinutes,
                "second" => (decimal)span.TotalSeconds,
                _ => throw new DomainException($"函数[{text}]的日期单位仅支持 day/hour/minute/second")
            };
        }

        private static DateTime ReadDate(object? value, string text) => value switch
        {
            DateTime date => date,
            DateTimeOffset offset => offset.UtcDateTime,
            string dateText when DateTime.TryParse(dateText, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsed) => parsed,
            _ => throw new DomainException($"函数[{text}]的日期参数格式非法")
        };

        /// <summary>解析 <c>@bean.method(args)</c> / <c>@bean</c>（源 SpEL BeanResolver）</summary>
        private object? InvokeBean(string text)
        {
            var body = text[1..].Trim();
            if (body.Length == 0)
            {
                throw new DomainException("SpEL Bean 名称不能为空");
            }

            var dot = body.IndexOf('.');
            var beanName = dot < 0 ? body : body[..dot];
            var methodName = dot < 0 ? null : body[(dot + 1)..];

            // 参数表始终消费掉（保存期校验也要走完语法），但不求值
            var arguments = new List<object?>();
            if (methodName is not null && Match(TokenKind.LeftParen))
            {
                if (!Match(TokenKind.RightParen))
                {
                    do
                    {
                        arguments.Add(ParsePrimary().Raw);
                    }
                    while (Match(TokenKind.Comma));
                    Expect(TokenKind.RightParen);
                }
            }

            if (Suppressed)
            {
                return null;
            }
            if (_beans is null)
            {
                throw new DomainException($"未配置 SpEL Bean 解析器，无法求值[{text}]");
            }

            var bean = _beans.Resolve(beanName)
                       ?? throw new DomainException($"SpEL Bean[{beanName}]未注册");

            return methodName is null
                ? bean
                : WorkflowSpelBeanInvoker.Invoke(beanName, bean, methodName, arguments);
        }

        private object? Lookup(string name)
        {
            var key = name.TrimStart('#', '$');
            if (_variables is not null && _variables.TryGetValue(key, out var value))
            {
                return Normalize(value);
            }
            return null;
        }

        private bool Compare(TokenKind op, Value left, Value right)
        {
            if (op is TokenKind.Equal or TokenKind.NotEqual)
            {
                var equal = AreEqual(left, right);
                return op == TokenKind.Equal ? equal : !equal;
            }

            if (!TryNumber(left.Raw, out var leftNumber) || !TryNumber(right.Raw, out var rightNumber))
            {
                if (Suppressed)
                {
                    return false;
                }
                throw new DomainException("条件表达式的数值比较两侧必须为数字");
            }

            return op switch
            {
                TokenKind.Greater => leftNumber > rightNumber,
                TokenKind.GreaterOrEqual => leftNumber >= rightNumber,
                TokenKind.Less => leftNumber < rightNumber,
                _ => leftNumber <= rightNumber
            };
        }

        private static bool AreEqual(Value left, Value right)
        {
            if (left.Raw is null || right.Raw is null)
            {
                return left.Raw is null && right.Raw is null;
            }
            if (TryNumber(left.Raw, out var leftNumber) && TryNumber(right.Raw, out var rightNumber))
            {
                return leftNumber == rightNumber;
            }
            return string.Equals(Text(left.Raw), Text(right.Raw), StringComparison.Ordinal);
        }

        private static bool TryNumber(object? value, out decimal number)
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

        private Token Current => _position < _tokens.Count ? _tokens[_position] : new Token(TokenKind.End, "");

        private Token Next() => _position < _tokens.Count ? _tokens[_position++] : new Token(TokenKind.End, "");

        private bool Match(TokenKind kind)
        {
            if (Current.Kind != kind)
            {
                return false;
            }
            _position++;
            return true;
        }

        private void Expect(TokenKind kind)
        {
            if (!Match(kind))
            {
                throw new DomainException("条件表达式括号不匹配");
            }
        }

        internal static List<Token> Tokenize(string expression)
        {
            var tokens = new List<Token>();
            var index = 0;
            while (index < expression.Length)
            {
                var current = expression[index];
                if (char.IsWhiteSpace(current))
                {
                    index++;
                    continue;
                }

                if (char.IsDigit(current) || (current == '-' && index + 1 < expression.Length
                                                          && char.IsDigit(expression[index + 1])
                                                          && (tokens.Count == 0 || tokens[^1].Kind is not (TokenKind.Number or TokenKind.String or TokenKind.Identifier or TokenKind.RightParen))))
                {
                    var start = index;
                    index++;
                    while (index < expression.Length && (char.IsDigit(expression[index]) || expression[index] == '.'))
                    {
                        index++;
                    }
                    tokens.Add(new Token(TokenKind.Number, expression[start..index]));
                    continue;
                }

                if (current is '\'' or '"')
                {
                    var quote = current;
                    var start = ++index;
                    while (index < expression.Length && expression[index] != quote)
                    {
                        index++;
                    }
                    tokens.Add(new Token(TokenKind.String, expression[start..index]));
                    index++;
                    continue;
                }

                if ((current == '#' || current == '$') && index + 1 < expression.Length
                    && expression[index + 1] == '{')
                {
                    // 模板段落：整体作为一个值参与比较（#{表达式} 求值、${变量} 取值）
                    var end = FindTemplateEnd(expression, index + 2);
                    if (end < 0)
                    {
                        throw new DomainException($"表达式模板缺少右括号[{expression}]");
                    }
                    var inner = expression[(index + 2)..end].Trim();
                    tokens.Add(new Token(TokenKind.Template, current + inner));
                    index = end + 1;
                    continue;
                }

                if (current is '#' or '$' or '@' || char.IsLetter(current) || current == '_')
                {
                    var start = index;
                    index++;
                    while (index < expression.Length
                           && (char.IsLetterOrDigit(expression[index]) || expression[index] is '_' or '.'))
                    {
                        index++;
                    }
                    var word = expression[start..index];
                    tokens.Add(word.ToLowerInvariant() switch
                    {
                        "true" => new Token(TokenKind.True, word),
                        "false" => new Token(TokenKind.False, word),
                        "null" => new Token(TokenKind.Null, word),
                        "and" => new Token(TokenKind.And, word),
                        "or" => new Token(TokenKind.Or, word),
                        "not" => new Token(TokenKind.Not, word),
                        _ => new Token(TokenKind.Identifier, word)
                    });
                    continue;
                }

                var matched = false;
                foreach (var (text, kind) in Operators)
                {
                    if (string.CompareOrdinal(expression, index, text, 0, text.Length) != 0)
                    {
                        continue;
                    }
                    tokens.Add(new Token(kind, text));
                    index += text.Length;
                    matched = true;
                    break;
                }
                if (!matched)
                {
                    throw new DomainException($"条件表达式包含无法识别的字符[{current}]");
                }
            }

            return tokens;
        }

        private static readonly (string Text, TokenKind Kind)[] Operators =
        [
            ("&&", TokenKind.And), ("||", TokenKind.Or),
            ("==", TokenKind.Equal), ("!=", TokenKind.NotEqual), ("<>", TokenKind.NotEqual),
            (">=", TokenKind.GreaterOrEqual), ("<=", TokenKind.LessOrEqual),
            ("!", TokenKind.Not), (">", TokenKind.Greater), ("<", TokenKind.Less),
            ("(", TokenKind.LeftParen), (")", TokenKind.RightParen), (",", TokenKind.Comma),
            ("=", TokenKind.Equal),
            ("+", TokenKind.Plus), ("-", TokenKind.Minus), ("*", TokenKind.Star),
            ("/", TokenKind.Slash), ("%", TokenKind.Percent)
        ];

        internal enum TokenKind
        {
            End, Number, String, True, False, Null, Identifier, Template,
            Equal, NotEqual, Greater, GreaterOrEqual, Less, LessOrEqual,
            And, Or, Not, LeftParen, RightParen, Comma,
            Plus, Minus, Star, Slash, Percent
        }

        internal readonly record struct Token(TokenKind Kind, string Text);

        public readonly struct Value(object? raw)
        {
            public object? Raw { get; } = raw;

            public bool AsBool() => Raw switch
            {
                null => false,
                bool typed => typed,
                decimal typed => typed != 0,
                string typed => !string.IsNullOrEmpty(typed),
                IEnumerable typed when typed is not string => typed.Cast<object?>().Any(),
                _ => true
            };
        }
    }
}
