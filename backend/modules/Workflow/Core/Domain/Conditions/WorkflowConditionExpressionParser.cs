using System.Collections;
using System.Globalization;

using MudAdmin.SharedKernel.Domain;

using TokenKind = MudAdmin.Modules.Workflow.Domain.Conditions.WorkflowConditionExpressionLexer.TokenKind;
using Token = MudAdmin.Modules.Workflow.Domain.Conditions.WorkflowConditionExpressionLexer.Token;

namespace MudAdmin.Modules.Workflow.Domain.Conditions;

internal enum ExpressionValueKind { Unknown, Null, Number, String, Boolean }

/// <summary>表达式操作数：记录引用名、值类型与是否来自动态 Bean 调用。</summary>
[NonPersistentDomainType]
internal sealed record ExpressionOperand(string? Reference, ExpressionValueKind Kind, bool Dynamic);

/// <summary>表达式比较关系：规范化运算符与两侧操作数，供保存期静态校验使用。</summary>
[NonPersistentDomainType]
internal sealed record ExpressionComparison(string Operator, WorkflowConditionExpressionParser.Value Left,
    WorkflowConditionExpressionParser.Value Right);

/// <summary>表达式静态分析结果：引用的变量、操作数与比较关系。</summary>
[NonPersistentDomainType]
internal sealed record WorkflowConditionExpressionAnalysis(IReadOnlyList<string> References,
    IReadOnlyList<ExpressionOperand> Operands, IReadOnlyList<ExpressionComparison> Comparisons);

/// <summary>
/// 基础表达式语法解析：按优先级组织逻辑/比较/算术/乘除/基本操作数，求值语义委托给
/// <see cref="WorkflowConditionExpressionEvaluator"/>，词法来自 <see cref="WorkflowConditionExpressionLexer"/>。
/// <c>||</c> / <c>&amp;&amp;</c> 与 SpEL 一致采用短路求值：左侧已决定结果时右侧只做语法解析不求值。
/// </summary>
internal struct WorkflowConditionExpressionParser(string expression,
    IReadOnlyDictionary<string, object?>? variables, IWorkflowSpelBeanResolver? beans, bool validateOnly = false)
{
    private readonly List<Token> _tokens = WorkflowConditionExpressionLexer.Tokenize(expression);
    private readonly IReadOnlyDictionary<string, object?>? _variables = variables;
    private readonly IWorkflowSpelBeanResolver? _beans = beans;
    private int _position;

    internal List<string> References { get; } = [];
    internal List<ExpressionOperand> Operands { get; } = [];
    internal List<ExpressionComparison> Comparisons { get; } = [];

    /// <summary>当前是否处于"只校验语法、不求值"的上下文（保存期校验或短路右侧）</summary>
    internal bool Suppressed { get; set; } = validateOnly;

    internal IReadOnlyDictionary<string, object?>? Variables => _variables;

    internal IWorkflowSpelBeanResolver? Beans => _beans;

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

    internal Value ParseOr()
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
        return new Value(WorkflowConditionExpressionEvaluator.Compare(ref this, op, left, right));
    }

    /// <summary>加减（规则集赋值/票签表达式复用；字符串参与 + 时按拼接处理）</summary>
    private Value ParseAdditive()
    {
        var left = ParseMultiplicative();
        while (Current.Kind is TokenKind.Plus or TokenKind.Minus)
        {
            var op = Next().Kind;
            var right = ParseMultiplicative();
            left = new Value(Arithmetic(op, left, right),
                kind: op == TokenKind.Plus && (left.Kind == ExpressionValueKind.String
                                               || right.Kind == ExpressionValueKind.String)
                    ? ExpressionValueKind.String
                    : ExpressionValueKind.Number);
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
            left = new Value(Arithmetic(op, left, right),
                kind: op == TokenKind.Plus && (left.Kind == ExpressionValueKind.String
                                               || right.Kind == ExpressionValueKind.String)
                    ? ExpressionValueKind.String
                    : ExpressionValueKind.Number);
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
            return string.Concat(WorkflowConditionValueConverter.Text(left.Raw),
                WorkflowConditionValueConverter.Text(right.Raw));
        }
        if (!WorkflowConditionValueConverter.TryNumber(left.Raw, out var leftNumber)
            || !WorkflowConditionValueConverter.TryNumber(right.Raw, out var rightNumber))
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

    internal Value ParsePrimary()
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
            TokenKind.Number => decimal.TryParse(token.Text, NumberStyles.Float, CultureInfo.InvariantCulture,
                out var number)
                ? new Value(number, kind: ExpressionValueKind.Number)
                : throw new DomainException($"条件表达式数字格式非法[{token.Text}]"),
            TokenKind.String => new Value(token.Text, kind: ExpressionValueKind.String),
            TokenKind.True => new Value(true, kind: ExpressionValueKind.Boolean),
            TokenKind.False => new Value(false, kind: ExpressionValueKind.Boolean),
            TokenKind.Null => new Value(null, kind: ExpressionValueKind.Null),
            TokenKind.Identifier => WorkflowConditionExpressionEvaluator.ResolveIdentifier(ref this, token.Text),
            TokenKind.Template => EvaluateTemplateToken(token.Text),
            _ => throw new DomainException($"条件表达式无法解析[{token.Text}]")
        };
    }

    /// <summary>解析表达式内的 #{...}/ ${...} 段落</summary>
    private Value EvaluateTemplateToken(string token)
    {
        var prefix = token[0];
        var inner = token[1..].Trim();
        if (prefix == '$')
        {
            var reference = inner.TrimStart('#', '$');
            if (!WorkflowConditionPath.TryParse(reference, out var path))
            {
                throw new DomainException($"条件变量 [{inner}] 非法");
            }
            References.Add(path.Reference);
            Operands.Add(new ExpressionOperand(path.Reference, ExpressionValueKind.Unknown, false));
            return new Value(Suppressed ? null : WorkflowConditionTemplate.VariableValue(_variables, inner),
                path.Reference);
        }
        var nestedParser = new WorkflowConditionExpressionParser(inner, _variables, _beans, validateOnly: Suppressed);
        var nested = nestedParser.Parse();
        References.AddRange(nestedParser.References);
        Operands.AddRange(nestedParser.Operands);
        Comparisons.AddRange(nestedParser.Comparisons);
        return nested;
    }

    internal Token Current => _position < _tokens.Count ? _tokens[_position] : new Token(TokenKind.End, "");

    internal Token Next() => _position < _tokens.Count ? _tokens[_position++] : new Token(TokenKind.End, "");

    internal bool Match(TokenKind kind)
    {
        if (Current.Kind != kind)
        {
            return false;
        }
        _position++;
        return true;
    }

    internal void Expect(TokenKind kind)
    {
        if (!Match(kind))
        {
            throw new DomainException("条件表达式括号不匹配");
        }
    }

    internal static ExpressionValueKind InferExpressionKind(object? value) => value switch
    {
        null => ExpressionValueKind.Null,
        bool => ExpressionValueKind.Boolean,
        string => ExpressionValueKind.String,
        decimal or int or long or double or float => ExpressionValueKind.Number,
        _ => ExpressionValueKind.Unknown
    };

    internal readonly struct Value(object? raw, string? reference = null,
        ExpressionValueKind? kind = null, bool dynamicValue = false)
    {
        public object? Raw { get; } = raw;
        public string? Reference { get; } = reference;
        public bool Dynamic { get; } = dynamicValue;
        public ExpressionValueKind Kind { get; } = reference is not null
            ? ExpressionValueKind.Unknown
            : kind ?? InferExpressionKind(raw);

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
