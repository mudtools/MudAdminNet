using System.Globalization;
using System.Text.Json;

namespace RuoYi.Modules.Workflow.Domain;

/// <summary>
/// 跳转条件求值（对应源 warm-flow <c>ExpressionUtil.evalCondition</c> + <c>condition/*Strategy</c>）：
/// ① 内置条件 DSL：<c>&lt;type&gt;@@&lt;变量&gt;|&lt;值&gt;</c>，type ∈ eq/ne/gt/ge/lt/le/like/notLike；
/// ② spel/snel/default 前缀：按基础布尔表达式求值（比较、逻辑、括号、字符串/数字/布尔字面量）。
/// 条件为空视为通过（源端空条件分支默认执行）；求值异常一律抛业务异常，避免静默走错分支。
/// </summary>
public static class WorkflowCondition
{
    /// <summary>求值条件；condition 为空返回 true</summary>
    public static bool Evaluate(string? condition, IReadOnlyDictionary<string, object?>? variables)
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
            return ExpressionParser.Evaluate(text, variables);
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
            "spel" or "snel" or "default" => ExpressionParser.Evaluate(body, variables),
            _ => throw new DomainException($"不支持的条件表达式类型[{type}]")
        };
    }

    /// <summary>求值纯布尔表达式（票签表达式策略与无前缀条件复用）</summary>
    public static bool EvaluateExpression(string? expression, IReadOnlyDictionary<string, object?>? variables)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return false;
        }
        return ExpressionParser.Evaluate(Unwrap(expression.Trim()), variables);
    }

    /// <summary>剥离 ${...} / #{...} 包裹（源端 default 策略即 ${flag == 5} 形式）</summary>
    public static string Unwrap(string expression)
    {
        var text = expression.Trim();
        if (text.Length > 3 && (text.StartsWith("${", StringComparison.Ordinal) || text.StartsWith("#{", StringComparison.Ordinal))
                           && text.EndsWith('}'))
        {
            var inner = text[2..^1].Trim();
            // #{@bean.method()} 属于 SpEL 调用，本端不支持
            if (text.StartsWith("#{", StringComparison.Ordinal) && inner.Contains('@'))
            {
                throw new DomainException($"暂不支持 Bean 表达式[{text}]，请改用变量比较");
            }
            return inner;
        }
        return text;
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
        JsonElement element => element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.GetDecimal().ToString(CultureInfo.InvariantCulture),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Null => null,
            _ => element.GetRawText()
        },
        decimal number => number.ToString(CultureInfo.InvariantCulture),
        double number => number.ToString(CultureInfo.InvariantCulture),
        float number => number.ToString(CultureInfo.InvariantCulture),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()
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

    /// <summary>
    /// 基础布尔表达式解析（spel/snel/default 前缀与无前缀条件的兜底实现）。
    /// 支持：== != &gt; &gt;= &lt; &lt;= &amp;&amp; || ! 括号、变量（#v/$v/裸标识符）、数字/字符串/布尔/null 字面量。
    /// </summary>
    private struct ExpressionParser
    {
        private readonly List<Token> _tokens;
        private readonly IReadOnlyDictionary<string, object?>? _variables;
        private int _position;

        private ExpressionParser(string expression, IReadOnlyDictionary<string, object?>? variables)
        {
            _tokens = Tokenize(expression);
            _variables = variables;
        }

        public static bool Evaluate(string expression, IReadOnlyDictionary<string, object?>? variables)
            => new ExpressionParser(expression, variables).ParseOr().AsBool();

        private Value ParseOr()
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
                TokenKind.Identifier => new Value(Lookup(token.Text)),
                _ => throw new DomainException($"条件表达式无法解析[{token.Text}]")
            };
        }

        private object? Lookup(string name)
        {
            var key = name.TrimStart('#', '$');
            if (_variables is not null && _variables.TryGetValue(key, out var value))
            {
                return value is JsonElement element ? Normalize(element) : value;
            }
            return null;
        }

        private static object? Normalize(JsonElement element) => element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.GetDecimal(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null,
            _ => element.GetRawText()
        };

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

                if (current is '#' or '$' || char.IsLetter(current) || current == '_')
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
            ("(", TokenKind.LeftParen), (")", TokenKind.RightParen),
            ("=", TokenKind.Equal)
        ];

        private enum TokenKind
        {
            End, Number, String, True, False, Null, Identifier,
            Equal, NotEqual, Greater, GreaterOrEqual, Less, LessOrEqual,
            And, Or, Not, LeftParen, RightParen
        }

        private readonly record struct Token(TokenKind Kind, string Text);

        private readonly struct Value(object? raw)
        {
            public object? Raw { get; } = raw;

            public bool AsBool() => Raw switch
            {
                null => false,
                bool typed => typed,
                decimal typed => typed != 0,
                string typed => !string.IsNullOrEmpty(typed),
                _ => true
            };
        }
    }
}
