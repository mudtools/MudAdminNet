using Kind = MudAdmin.Modules.Workflow.Domain.WorkflowCondition.ExpressionParser.TokenKind;
using Token = MudAdmin.Modules.Workflow.Domain.WorkflowCondition.ExpressionParser.Token;

namespace MudAdmin.Modules.Workflow.Domain;

public static partial class WorkflowCondition
{
    /// <summary>表达式词法单元；数组下标作为路径标识符的一部分，仍由路径解析器校验。</summary>
    internal static List<Token> TokenizeExpression(string expression)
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
                && (tokens.Count == 0 || tokens[^1].Kind is not (Kind.Number or Kind.String or Kind.Identifier or Kind.RightParen)))
            {
                var start = index++;
                while (index < expression.Length && (char.IsDigit(expression[index]) || expression[index] == '.'))
                {
                    index++;
                }
                tokens.Add(new Token(Kind.Number, expression[start..index]));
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
                tokens.Add(new Token(Kind.String, expression[start..index]));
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
                tokens.Add(new Token(Kind.Template, current + expression[(index + 2)..end].Trim()));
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
                    "true" => new Token(Kind.True, word),
                    "false" => new Token(Kind.False, word),
                    "null" => new Token(Kind.Null, word),
                    "and" => new Token(Kind.And, word),
                    "or" => new Token(Kind.Or, word),
                    "not" => new Token(Kind.Not, word),
                    _ => new Token(Kind.Identifier, word)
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

    private static readonly (string Text, Kind Kind)[] Operators =
    [
        ("&&", Kind.And), ("||", Kind.Or),
        ("==", Kind.Equal), ("!=", Kind.NotEqual), ("<>", Kind.NotEqual),
        (">=", Kind.GreaterOrEqual), ("<=", Kind.LessOrEqual),
        ("!", Kind.Not), (">", Kind.Greater), ("<", Kind.Less),
        ("(", Kind.LeftParen), (")", Kind.RightParen), (",", Kind.Comma),
        ("=", Kind.Equal),
        ("+", Kind.Plus), ("-", Kind.Minus), ("*", Kind.Star),
        ("/", Kind.Slash), ("%", Kind.Percent)
    ];
}
