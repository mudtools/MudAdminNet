using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.Workflow.Domain.Conditions;

/// <summary>
/// 条件表达式词法：把表达式切成词法单元，并定位模板段落的右花括号。
/// 只处理字符扫描与操作符匹配，不做语法与求值。
/// </summary>
internal static class WorkflowConditionExpressionLexer
{
    internal enum TokenKind
    {
        End, Number, String, True, False, Null, Identifier, Template,
        Equal, NotEqual, Greater, GreaterOrEqual, Less, LessOrEqual,
        And, Or, Not, LeftParen, RightParen, Comma,
        Plus, Minus, Star, Slash, Percent
    }

    /// <summary>表达式词法单元；数组下标作为路径标识符的一部分，仍由路径解析器校验。</summary>
    internal readonly record struct Token(TokenKind Kind, string Text);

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
            if (char.IsDigit(current) || current == '-' && index + 1 < expression.Length
                && char.IsDigit(expression[index + 1])
                && (tokens.Count == 0 || tokens[^1].Kind is not (TokenKind.Number or TokenKind.String
                    or TokenKind.Identifier or TokenKind.RightParen)))
            {
                var start = index++;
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
                if (index >= expression.Length)
                {
                    throw new DomainException("条件表达式字符串缺少结束引号");
                }
                tokens.Add(new Token(TokenKind.String, expression[start..index]));
                index++;
                continue;
            }
            if ((current is '#' or '$') && index + 1 < expression.Length && expression[index + 1] == '{')
            {
                var end = FindTemplateEnd(expression, index + 2);
                if (end < 0)
                {
                    throw new DomainException($"表达式模板缺少右括号[{expression}]");
                }
                tokens.Add(new Token(TokenKind.Template, current + expression[(index + 2)..end].Trim()));
                index = end + 1;
                continue;
            }
            if (current is '#' or '$' or '@' || char.IsLetter(current) || current == '_')
            {
                var start = index++;
                while (index < expression.Length)
                {
                    if (char.IsLetterOrDigit(expression[index]) || expression[index] is '_' or '.')
                    {
                        index++;
                        continue;
                    }
                    if (expression[index] != '[')
                    {
                        break;
                    }
                    index++;
                    var subscript = index;
                    while (index < expression.Length && char.IsAsciiDigit(expression[index]))
                    {
                        index++;
                    }
                    if (index == subscript || index >= expression.Length || expression[index] != ']')
                    {
                        throw new DomainException("条件表达式的数组下标必须是数字");
                    }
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

    /// <summary>定位模板段落结束的右花括号（跳过字符串字面量并计入嵌套花括号）</summary>
    internal static int FindTemplateEnd(string text, int start)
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
}
