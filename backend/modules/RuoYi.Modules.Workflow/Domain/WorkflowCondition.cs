using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace RuoYi.Modules.Workflow.Domain;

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

    /// <summary>剥离 ${...} / #{...} 包裹（源端 default 策略即 ${flag == 5} 形式）</summary>
    public static string Unwrap(string expression)
    {
        var text = expression.Trim();
        return IsWrapped(text, "${") || IsWrapped(text, "#{") ? text[2..^1].Trim() : text;
    }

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

    private static object EvaluateMixedTemplate(string text, IReadOnlyDictionary<string, object?>? variables,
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
        => new ExpressionParser(expression, variables, beans).ParseOr().Raw;

    /// <summary>
    /// 基础表达式解析（spel/snel/default 前缀、票签表达式、办理人/监听器 Bean 调用的兜底实现）。
    /// 支持：== != &gt; &gt;= &lt; &lt;= &amp;&amp; || ! 括号、变量（#v/$v/裸标识符）、
    /// 数字/字符串/布尔/null 字面量，以及 <c>@bean.method(args)</c>（源 SpEL BeanResolver）。
    /// </summary>
    private struct ExpressionParser
    {
        private readonly List<Token> _tokens;
        private readonly IReadOnlyDictionary<string, object?>? _variables;
        private readonly IWorkflowSpelBeanResolver? _beans;
        private int _position;

        public ExpressionParser(string expression, IReadOnlyDictionary<string, object?>? variables,
            IWorkflowSpelBeanResolver? beans)
        {
            _tokens = Tokenize(expression);
            _variables = variables;
            _beans = beans;
        }

        public Value ParseOr()
        {
            var left = ParseAnd();
            while (Match(TokenKind.Or))
            {
                var right = ParseAnd();
                left = new Value(left.AsBool() || right.AsBool());
            }
            return left;
        }

        private Value ParseAnd()
        {
            var left = ParseUnary();
            while (Match(TokenKind.And))
            {
                var right = ParseUnary();
                left = new Value(left.AsBool() && right.AsBool());
            }
            return left;
        }

        private Value ParseUnary()
        {
            if (Match(TokenKind.Not))
            {
                return new Value(!ParseUnary().AsBool());
            }
            return ParseComparison();
        }

        private Value ParseComparison()
        {
            var left = ParsePrimary();
            if (Current.Kind is not (TokenKind.Equal or TokenKind.NotEqual or TokenKind.Greater
                or TokenKind.GreaterOrEqual or TokenKind.Less or TokenKind.LessOrEqual))
            {
                return left;
            }

            var op = Next().Kind;
            var right = ParsePrimary();
            return new Value(Compare(op, left, right));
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
            var prefix = token[0];
            var inner = token[1..].Trim();
            return prefix == '$'
                ? VariableValue(_variables, inner)
                : ParseValue(inner, _variables, _beans);
        }

        /// <summary>标识符求值：@ 开头为 Bean 调用，其余为流程变量</summary>
        private object? ResolveIdentifier(string text)
            => text.StartsWith('@') ? InvokeBean(text) : Lookup(text);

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
            if (_beans is null)
            {
                throw new DomainException($"未配置 SpEL Bean 解析器，无法求值[{text}]");
            }

            var bean = _beans.Resolve(beanName)
                       ?? throw new DomainException($"SpEL Bean[{beanName}]未注册");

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

        private static bool Compare(TokenKind op, Value left, Value right)
        {
            if (op is TokenKind.Equal or TokenKind.NotEqual)
            {
                var equal = AreEqual(left, right);
                return op == TokenKind.Equal ? equal : !equal;
            }

            if (!TryNumber(left.Raw, out var leftNumber) || !TryNumber(right.Raw, out var rightNumber))
            {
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

        private static List<Token> Tokenize(string expression)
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
            ("=", TokenKind.Equal)
        ];

        private enum TokenKind
        {
            End, Number, String, True, False, Null, Identifier, Template,
            Equal, NotEqual, Greater, GreaterOrEqual, Less, LessOrEqual,
            And, Or, Not, LeftParen, RightParen, Comma
        }

        private readonly record struct Token(TokenKind Kind, string Text);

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
