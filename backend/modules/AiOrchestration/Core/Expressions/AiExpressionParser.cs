using System.Globalization;

using System.Diagnostics;

namespace MudAdmin.Modules.AiOrchestration.Expressions;

/// <summary>
/// 表达式解析器（白名单子集，非图灵完备）：变量路径、字面量、只读函数与逻辑/比较/算术运算。
/// 只做语法分析，引用合法性由编译器按上下文（条件边 vs 模板）判定。
/// </summary>
public sealed class AiExpressionParser
{
    private readonly string _code;
    private readonly string _source;
    private int _position;

    public AiExpressionParser(string source, string code)
    {
        _source = source ?? string.Empty;
        _code = code;
    }

    /// <summary>解析完整表达式；存在未消费字符即视为语法错误。</summary>
    public AiExpressionNode Parse()
    {
        var node = ParseOr();
        SkipWhiteSpace();
        if (!IsEnd)
        {
            Fail($"表达式末尾存在无法解析的内容：{Describe(_source[_position])}");
        }

        return node;
    }

    private AiExpressionNode ParseOr()
    {
        var left = ParseAnd();
        while (TryMatch("||"))
        {
            var right = ParseAnd();
            left = new AiBinaryNode("||", left, right);
        }

        return left;
    }

    private AiExpressionNode ParseAnd()
    {
        var left = ParseComparison();
        while (TryMatch("&&"))
        {
            var right = ParseComparison();
            left = new AiBinaryNode("&&", left, right);
        }

        return left;
    }

    private AiExpressionNode ParseComparison()
    {
        var left = ParseAdditive();
        foreach (var op in new[] { "==", "!=", "<=", ">=", "<", ">" })
        {
            if (TryMatch(op))
            {
                return new AiBinaryNode(op, left, ParseAdditive());
            }
        }

        return left;
    }

    private AiExpressionNode ParseAdditive()
    {
        var left = ParseMultiplicative();
        while (true)
        {
            if (TryMatch("+"))
            {
                left = new AiBinaryNode("+", left, ParseMultiplicative());
            }
            else if (TryMatch("-"))
            {
                left = new AiBinaryNode("-", left, ParseMultiplicative());
            }
            else
            {
                return left;
            }
        }
    }

    private AiExpressionNode ParseMultiplicative()
    {
        var left = ParseUnary();
        while (true)
        {
            if (TryMatch("*"))
            {
                left = new AiBinaryNode("*", left, ParseUnary());
            }
            else if (TryMatch("/"))
            {
                left = new AiBinaryNode("/", left, ParseUnary());
            }
            else if (TryMatch("%"))
            {
                left = new AiBinaryNode("%", left, ParseUnary());
            }
            else
            {
                return left;
            }
        }
    }

    private AiExpressionNode ParseUnary()
    {
        if (TryMatch("!"))
        {
            return new AiUnaryNode("!", ParseUnary());
        }

        if (TryMatch("-"))
        {
            return new AiUnaryNode("-", ParseUnary());
        }

        return ParsePrimary();
    }

    private AiExpressionNode ParsePrimary()
    {
        SkipWhiteSpace();
        if (IsEnd)
        {
            Fail("表达式意外结束");
        }

        var current = _source[_position];
        if (current == '(')
        {
            _position++;
            var node = ParseOr();
            SkipWhiteSpace();
            Expect(")");
            return node;
        }

        if (current == '\'' || current == '"')
        {
            return new AiLiteralNode(ParseString(current));
        }

        if (char.IsDigit(current) || (current == '.' && _position + 1 < _source.Length && char.IsDigit(_source[_position + 1])))
        {
            return new AiLiteralNode(ParseNumber());
        }

        if (char.IsLetter(current) || current == '_')
        {
            var identifier = ParseIdentifier();
            SkipWhiteSpace();
            if (!IsEnd && _source[_position] == '(')
            {
                return ParseCall(identifier);
            }

            // 关键字字面量优先于变量路径，避免 true/false/null 被当成变量根而被编译器拒绝
            switch (identifier)
            {
                case "true":
                    return new AiLiteralNode(true);
                case "false":
                    return new AiLiteralNode(false);
                case "null":
                    return new AiLiteralNode(null);
            }

            var selectors = new List<string>();
            while (true)
            {
                if (TryMatch("."))
                {
                    selectors.Add(ParseIdentifier());
                }
                else if (TryMatch("["))
                {
                    SkipWhiteSpace();
                    selectors.Add(ExpectSelectorKey());
                    SkipWhiteSpace();
                    Expect("]");
                }
                else
                {
                    break;
                }
            }

            return new AiVariablePathNode(identifier, selectors);
        }

        Fail($"表达式出现无法识别的符号：{Describe(current)}");
        throw new UnreachableException();
    }

    private AiFunctionCallNode ParseCall(string name)
    {
        Expect("(");
        var arguments = new List<AiExpressionNode>();
        SkipWhiteSpace();
        if (TryMatch(")"))
        {
            return new AiFunctionCallNode(name, arguments);
        }

        while (true)
        {
            arguments.Add(ParseOr());
            SkipWhiteSpace();
            if (TryMatch(","))
            {
                continue;
            }

            Expect(")");
            return new AiFunctionCallNode(name, arguments);
        }
    }

    private string ExpectSelectorKey()
    {
        if (IsEnd)
        {
            Fail("下标表达式意外结束");
        }

        var current = _source[_position];
        if (current == '\'' || current == '"')
        {
            return ParseString(current);
        }

        var start = _position;
        while (!IsEnd && (char.IsLetterOrDigit(_source[_position]) || _source[_position] is '_' or '-' or '.'))
        {
            _position++;
        }

        if (start == _position)
        {
            Fail("下标必须为字符串或字段名");
        }

        return _source[start.._position];
    }

    private string ParseString(char quote)
    {
        _position++;
        var builder = new System.Text.StringBuilder();
        while (!IsEnd)
        {
            var current = _source[_position++];
            if (current == '\\' && !IsEnd)
            {
                var escaped = _source[_position++];
                builder.Append(escaped switch
                {
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    _ => escaped
                });
                continue;
            }

            if (current == quote)
            {
                return builder.ToString();
            }

            builder.Append(current);
        }

        Fail("字符串字面量缺少结束引号");
        throw new UnreachableException();
    }

    private object ParseNumber()
    {
        var start = _position;
        while (!IsEnd && char.IsDigit(_source[_position]))
        {
            _position++;
        }

        if (_position + 1 < _source.Length && _source[_position] == '.' && char.IsDigit(_source[_position + 1]))
        {
            _position++;
            while (!IsEnd && char.IsDigit(_source[_position]))
            {
                _position++;
            }
        }

        if (!IsEnd && (_source[_position] is 'e' or 'E'))
        {
            _position++;
            if (!IsEnd && (_source[_position] is '+' or '-'))
            {
                _position++;
            }

            while (!IsEnd && char.IsDigit(_source[_position]))
            {
                _position++;
            }
        }

        var text = _source[start.._position];
        if (!text.Contains('.') && !text.Contains('e', StringComparison.OrdinalIgnoreCase)
            && long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer))
        {
            return integer;
        }

        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var real))
        {
            Fail($"非法数字字面量：{text}");
        }

        return real;
    }

    private string ParseIdentifier()
    {
        var start = _position;
        while (!IsEnd && (char.IsLetterOrDigit(_source[_position]) || _source[_position] == '_'))
        {
            _position++;
        }

        return _source[start.._position];
    }

    private bool IsEnd => _position >= _source.Length;

    private void SkipWhiteSpace()
    {
        while (!IsEnd && char.IsWhiteSpace(_source[_position]))
        {
            _position++;
        }
    }

    private bool TryMatch(string token)
    {
        SkipWhiteSpace();
        if (IsEnd || _source.Length - _position < token.Length)
        {
            return false;
        }

        // 只做整段 token 精确匹配，避免把 "==" 误判为 "="、"&&" 误判为 "&"
        if (!_source.AsSpan(_position, token.Length).SequenceEqual(token))
        {
            return false;
        }

        _position += token.Length;
        return true;
    }

    private void Expect(string token)
    {
        SkipWhiteSpace();
        if (!TryMatch(token))
        {
            Fail($"缺少预期符号 {token}");
        }
    }

    private static string Describe(char value) => $"'{value}'";

    private void Fail(string message) => throw new AiExpressionException(_code, $"{message}（表达式：{_source}）");

    /// <summary>便捷入口：解析成功返回节点，失败返回 null。</summary>
    public static AiExpressionNode? TryParse(string source, string code)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return null;
        }

        try
        {
            return new AiExpressionParser(source, code).Parse();
        }
        catch (AiExpressionException)
        {
            return null;
        }
    }
}
