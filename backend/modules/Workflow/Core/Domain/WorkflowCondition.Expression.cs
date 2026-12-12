using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.Json;

using MudAdmin.Modules.Workflow.Domain.Conditions;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.Workflow.Domain;

public static partial class WorkflowCondition
{
    /// <summary>
    /// 基础表达式解析（spel/snel/default 前缀、票签表达式、办理人/监听器 Bean 调用的兜底实现）。
    /// 支持：== != &gt; &gt;= &lt; &lt;= &amp;&amp; || ! 括号、变量（#v/$v/裸标识符）、
    /// 数字/字符串/布尔/null 字面量，以及 <c>@bean.method(args)</c>（源 SpEL BeanResolver）。
    /// <c>||</c> / <c>&amp;&amp;</c> 与 SpEL 一致采用短路求值：左侧已决定结果时右侧只做语法解析不求值。
    /// </summary>
    internal struct ExpressionParser(string expression, IReadOnlyDictionary<string, object?>? variables,
        IWorkflowSpelBeanResolver? beans, bool validateOnly = false)
    {
        private readonly List<Token> _tokens = Tokenize(expression);
        private readonly IReadOnlyDictionary<string, object?>? _variables = variables;
        private readonly IWorkflowSpelBeanResolver? _beans = beans;
        private readonly bool _validateOnly = validateOnly;
        private int _position = 0;
        internal List<string> References { get; } = [];
        internal List<ExpressionOperand> Operands { get; } = [];
        internal List<ExpressionComparison> Comparisons { get; } = [];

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
                TokenKind.Number => decimal.TryParse(token.Text, NumberStyles.Float, CultureInfo.InvariantCulture,
                    out var number)
                    ? new Value(number, kind: ExpressionValueKind.Number)
                    : throw new DomainException($"条件表达式数字格式非法[{token.Text}]"),
                TokenKind.String => new Value(token.Text, kind: ExpressionValueKind.String),
                TokenKind.True => new Value(true, kind: ExpressionValueKind.Boolean),
                TokenKind.False => new Value(false, kind: ExpressionValueKind.Boolean),
                TokenKind.Null => new Value(null, kind: ExpressionValueKind.Null),
                TokenKind.Identifier => ResolveIdentifier(token.Text),
                TokenKind.Template => EvaluateTemplateToken(token.Text),
                _ => throw new DomainException($"条件表达式无法解析[{token.Text}]")
            };
        }

        /// <summary>解析表达式内的 #{...}/ ${...} 段落（对应源 SpEL TemplateParserContext）</summary>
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
                return new Value(Suppressed ? null : VariableValue(_variables, inner), path.Reference);
            }
            var nestedParser = new ExpressionParser(inner, _variables, _beans, validateOnly: Suppressed);
            var nested = nestedParser.Parse();
            References.AddRange(nestedParser.References);
            Operands.AddRange(nestedParser.Operands);
            Comparisons.AddRange(nestedParser.Comparisons);
            return nested;
        }

        /// <summary>标识符求值：@ 开头为 Bean 调用，后接括号为内置函数，其余为流程变量</summary>
        private Value ResolveIdentifier(string text)
            => text.StartsWith('@') ? InvokeBean(text)
                : Current.Kind == TokenKind.LeftParen ? InvokeFunction(text)
                : Lookup(text);

        /// <summary>
        /// 内置函数：字符串 upper/lower/trim/length/concat，数值 round/abs/min/max/sum，
        /// 日期差 dateDiff（保存期同样校验名称、参数个数与语法）。
        /// </summary>
        private Value InvokeFunction(string text)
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
            var kind = key is "upper" or "lower" or "trim" or "concat"
                ? ExpressionValueKind.String
                : ExpressionValueKind.Number;
            if (Suppressed)
            {
                return new Value(null, kind: kind);
            }

            var first = arguments.Count > 0 ? Text(arguments[0]) ?? string.Empty : string.Empty;
            return new Value(key switch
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
            }, kind: kind);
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
        private Value InvokeBean(string text)
        {
            var body = text[1..].Trim();
            Operands.Add(new ExpressionOperand(null, ExpressionValueKind.Unknown, true));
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
                return new Value(null, dynamicValue: true);
            }
            if (_beans is null)
            {
                throw new DomainException($"未配置 SpEL Bean 解析器，无法求值[{text}]");
            }

            var bean = _beans.Resolve(beanName)
                       ?? throw new DomainException($"SpEL Bean[{beanName}]未注册");

            return new Value(methodName is null
                ? bean
                : WorkflowSpelBeanInvoker.Invoke(beanName, bean, methodName, arguments), dynamicValue: true);
        }

        private Value Lookup(string name)
        {
            var key = name.TrimStart('#', '$');
            if (!WorkflowConditionPath.TryParse(key, out var path))
            {
                throw new DomainException($"条件变量 [{name}] 非法");
            }
            References.Add(path.Reference);
            var result = path.TryResolve(_variables, out var value)
                ? new Value(Normalize(value), path.Reference)
                : new Value(null, path.Reference);
            Operands.Add(new ExpressionOperand(path.Reference, ExpressionValueKind.Unknown, false));
            return result;
        }

        private bool Compare(TokenKind op, Value left, Value right)
        {
            Comparisons.Add(new ExpressionComparison(CanonicalOperator(op), left, right));
            if (op is TokenKind.Equal or TokenKind.NotEqual)
            {
                var equal = AreEqual(left, right);
                return op == TokenKind.Equal ? equal : !equal;
            }

            if (IsFormData(left) || IsFormData(right))
            {
                if (Suppressed)
                {
                    return false;
                }
                return CompareFormData(op, left, right);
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

        private static bool IsFormData(Value value)
            => value.Reference is { } reference
               && WorkflowConditionPath.TryParse(reference, out var path)
               && string.Equals(path.Root, WorkflowConditionPath.FormDataRoot, StringComparison.Ordinal);

        private static bool CompareFormData(TokenKind op, Value left, Value right)
        {
            var leftIsField = IsFormData(left);
            var actual = WorkflowConditionValue.FromObject((leftIsField ? left : right).Raw);
            var expected = WorkflowConditionValue.FromObject((leftIsField ? right : left).Raw);
            var effectiveOperator = leftIsField ? op : op switch
            {
                TokenKind.Greater => TokenKind.Less,
                TokenKind.GreaterOrEqual => TokenKind.LessOrEqual,
                TokenKind.Less => TokenKind.Greater,
                TokenKind.LessOrEqual => TokenKind.GreaterOrEqual,
                _ => op
            };
            return actual.Compare(CanonicalOperator(effectiveOperator), expected);
        }

        private static string CanonicalOperator(TokenKind op) => op switch
        {
            TokenKind.Equal => "eq",
            TokenKind.NotEqual => "ne",
            TokenKind.Greater => "gt",
            TokenKind.GreaterOrEqual => "ge",
            TokenKind.Less => "lt",
            TokenKind.LessOrEqual => "le",
            _ => throw new DomainException("不支持的表达式比较运算符")
        };

        private bool AreEqual(Value left, Value right)
        {
            if (left.Raw is null || right.Raw is null)
            {
                return left.Raw is null && right.Raw is null;
            }
            if (left.Raw is IEnumerable and not string || right.Raw is IEnumerable and not string
                || left.Raw is IDictionary || right.Raw is IDictionary)
            {
                if (Suppressed)
                {
                    return false;
                }
                throw new DomainException("条件表达式不支持文本化比较对象或数组");
            }
            if (IsFormData(left) || IsFormData(right))
            {
                return Suppressed || CompareFormData(TokenKind.Equal, left, right);
            }
            if (TryNumber(left.Raw, out var leftNumber) && TryNumber(right.Raw, out var rightNumber))
            {
                return leftNumber == rightNumber;
            }
            return string.Equals(Text(left.Raw), Text(right.Raw), StringComparison.Ordinal);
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

        internal static List<Token> Tokenize(string expression) => TokenizeExpression(expression);

        internal enum TokenKind
        {
            End, Number, String, True, False, Null, Identifier, Template,
            Equal, NotEqual, Greater, GreaterOrEqual, Less, LessOrEqual,
            And, Or, Not, LeftParen, RightParen, Comma,
            Plus, Minus, Star, Slash, Percent
        }

        internal readonly record struct Token(TokenKind Kind, string Text);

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

    internal enum ExpressionValueKind { Unknown, Null, Number, String, Boolean }

    [NonPersistentDomainType]
    internal sealed record ExpressionOperand(string? Reference, ExpressionValueKind Kind, bool Dynamic);

    [NonPersistentDomainType]
    internal sealed record ExpressionComparison(string Operator, ExpressionParser.Value Left,
        ExpressionParser.Value Right);

    [NonPersistentDomainType]
    internal sealed record WorkflowConditionExpressionAnalysis(IReadOnlyList<string> References,
        IReadOnlyList<ExpressionOperand> Operands, IReadOnlyList<ExpressionComparison> Comparisons);

    internal static ExpressionValueKind InferExpressionKind(object? value) => value switch
    {
        null => ExpressionValueKind.Null,
        bool => ExpressionValueKind.Boolean,
        string => ExpressionValueKind.String,
        decimal or int or long or double or float => ExpressionValueKind.Number,
        _ => ExpressionValueKind.Unknown
    };
}
