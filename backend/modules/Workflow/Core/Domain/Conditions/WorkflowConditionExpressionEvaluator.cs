using System.Collections;
using System.Globalization;

using MudAdmin.SharedKernel.Domain;

using TokenKind = MudAdmin.Modules.Workflow.Domain.Conditions.WorkflowConditionExpressionLexer.TokenKind;

namespace MudAdmin.Modules.Workflow.Domain.Conditions;

/// <summary>
/// 表达式求值语义：标识符/内置函数/SpEL Bean/模板变量的解析与比较判定。
/// 通过 <see cref="WorkflowConditionExpressionParser"/> 暴露的内部状态推进词法位置，不改变语法结构。
/// </summary>
internal static class WorkflowConditionExpressionEvaluator
{
    /// <summary>标识符求值：@ 开头为 Bean 调用，后接括号为内置函数，其余为流程变量</summary>
    internal static WorkflowConditionExpressionParser.Value ResolveIdentifier(
        ref WorkflowConditionExpressionParser parser, string text)
        => text.StartsWith('@') ? InvokeBean(ref parser, text)
            : parser.Current.Kind == TokenKind.LeftParen ? InvokeFunction(ref parser, text)
            : Lookup(ref parser, text);

    /// <summary>
    /// 内置函数：字符串 upper/lower/trim/length/concat，数值 round/abs/min/max/sum，
    /// 日期差 dateDiff（保存期同样校验名称、参数个数与语法）。
    /// </summary>
    private static WorkflowConditionExpressionParser.Value InvokeFunction(
        ref WorkflowConditionExpressionParser parser, string text)
    {
        var name = text.Trim();
        if (!WorkflowConditionValueConverter.FunctionNames.Contains(name))
        {
            throw new DomainException($"不支持的函数[{text}]");
        }

        var arguments = new List<object?>();
        parser.Expect(TokenKind.LeftParen);
        if (!parser.Match(TokenKind.RightParen))
        {
            do
            {
                arguments.Add(parser.ParseOr().Raw);
            }
            while (parser.Match(TokenKind.Comma));
            parser.Expect(TokenKind.RightParen);
        }

        var key = name.ToLowerInvariant();
        ValidateArgumentCount(key, text, arguments.Count);
        var kind = key is "upper" or "lower" or "trim" or "concat"
            ? ExpressionValueKind.String
            : ExpressionValueKind.Number;
        if (parser.Suppressed)
        {
            return new WorkflowConditionExpressionParser.Value(null, kind: kind);
        }

        var first = arguments.Count > 0 ? WorkflowConditionValueConverter.Text(arguments[0]) ?? string.Empty
            : string.Empty;
        return new WorkflowConditionExpressionParser.Value(key switch
        {
            "concat" => string.Concat(arguments.Select(
                argument => WorkflowConditionValueConverter.Text(argument) ?? string.Empty)),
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
        => WorkflowConditionValueConverter.TryNumber(value, out var number)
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
        var unit = arguments.Count > 2
            ? WorkflowConditionValueConverter.Text(arguments[2])?.Trim().ToLowerInvariant()
            : "day";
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
    private static WorkflowConditionExpressionParser.Value InvokeBean(
        ref WorkflowConditionExpressionParser parser, string text)
    {
        var body = text[1..].Trim();
        parser.Operands.Add(new ExpressionOperand(null, ExpressionValueKind.Unknown, true));
        if (body.Length == 0)
        {
            throw new DomainException("SpEL Bean 名称不能为空");
        }

        var dot = body.IndexOf('.');
        var beanName = dot < 0 ? body : body[..dot];
        var methodName = dot < 0 ? null : body[(dot + 1)..];

        // 参数表始终消费掉（保存期校验也要走完语法），但不求值
        var arguments = new List<object?>();
        if (methodName is not null && parser.Match(TokenKind.LeftParen))
        {
            if (!parser.Match(TokenKind.RightParen))
            {
                do
                {
                    arguments.Add(parser.ParsePrimary().Raw);
                }
                while (parser.Match(TokenKind.Comma));
                parser.Expect(TokenKind.RightParen);
            }
        }

        if (parser.Suppressed)
        {
            return new WorkflowConditionExpressionParser.Value(null, dynamicValue: true);
        }
        if (parser.Beans is null)
        {
            throw new DomainException($"未配置 SpEL Bean 解析器，无法求值[{text}]");
        }

        var bean = parser.Beans.Resolve(beanName)
                   ?? throw new DomainException($"SpEL Bean[{beanName}]未注册");

        return new WorkflowConditionExpressionParser.Value(methodName is null
            ? bean
            : WorkflowSpelBeanInvoker.Invoke(beanName, bean, methodName, arguments), dynamicValue: true);
    }

    private static WorkflowConditionExpressionParser.Value Lookup(
        ref WorkflowConditionExpressionParser parser, string name)
    {
        var key = name.TrimStart('#', '$');
        if (!WorkflowConditionPath.TryParse(key, out var path))
        {
            throw new DomainException($"条件变量 [{name}] 非法");
        }
        parser.References.Add(path.Reference);
        var result = path.TryResolve(parser.Variables, out var value)
            ? new WorkflowConditionExpressionParser.Value(WorkflowConditionTemplate.Normalize(value), path.Reference)
            : new WorkflowConditionExpressionParser.Value(null, path.Reference);
        parser.Operands.Add(new ExpressionOperand(path.Reference, ExpressionValueKind.Unknown, false));
        return result;
    }

    internal static bool Compare(ref WorkflowConditionExpressionParser parser, TokenKind op,
        WorkflowConditionExpressionParser.Value left, WorkflowConditionExpressionParser.Value right)
    {
        parser.Comparisons.Add(new ExpressionComparison(CanonicalOperator(op), left, right));
        if (op is TokenKind.Equal or TokenKind.NotEqual)
        {
            var equal = AreEqual(ref parser, left, right);
            return op == TokenKind.Equal ? equal : !equal;
        }

        if (IsFormData(left) || IsFormData(right))
        {
            if (parser.Suppressed)
            {
                return false;
            }
            return CompareFormData(op, left, right);
        }
        if (!WorkflowConditionValueConverter.TryNumber(left.Raw, out var leftNumber)
            || !WorkflowConditionValueConverter.TryNumber(right.Raw, out var rightNumber))
        {
            if (parser.Suppressed)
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

    private static bool IsFormData(WorkflowConditionExpressionParser.Value value)
        => value.Reference is { } reference
           && WorkflowConditionPath.TryParse(reference, out var path)
           && string.Equals(path.Root, WorkflowConditionPath.FormDataRoot, StringComparison.Ordinal);

    private static bool CompareFormData(TokenKind op, WorkflowConditionExpressionParser.Value left,
        WorkflowConditionExpressionParser.Value right)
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

    private static bool AreEqual(ref WorkflowConditionExpressionParser parser,
        WorkflowConditionExpressionParser.Value left, WorkflowConditionExpressionParser.Value right)
    {
        if (left.Raw is null || right.Raw is null)
        {
            return left.Raw is null && right.Raw is null;
        }
        if (left.Raw is IEnumerable and not string || right.Raw is IEnumerable and not string
            || left.Raw is IDictionary || right.Raw is IDictionary)
        {
            if (parser.Suppressed)
            {
                return false;
            }
            throw new DomainException("条件表达式不支持文本化比较对象或数组");
        }
        if (IsFormData(left) || IsFormData(right))
        {
            return parser.Suppressed || CompareFormData(TokenKind.Equal, left, right);
        }
        if (WorkflowConditionValueConverter.TryNumber(left.Raw, out var leftNumber)
            && WorkflowConditionValueConverter.TryNumber(right.Raw, out var rightNumber))
        {
            return leftNumber == rightNumber;
        }
        return string.Equals(WorkflowConditionValueConverter.Text(left.Raw),
            WorkflowConditionValueConverter.Text(right.Raw), StringComparison.Ordinal);
    }
}
