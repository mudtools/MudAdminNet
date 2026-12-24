namespace MudAdmin.Modules.AiOrchestration.Expressions;

/// <summary>表达式求值委托：按根标识符 + 选择器序列取值，未知路径返回 null。</summary>
public delegate object? AiValueResolver(AiVariablePathNode path);

/// <summary>
/// 表达式求值器：只做确定性纯计算。变量取值由调用方注入（<c>CanvasState</c>/编译期符号表），
/// 未知变量在模板模式保留原样并告警，在条件模式由编译器提前拒绝。
/// </summary>
public sealed class AiExpressionEvaluator(TimeProvider timeProvider)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

    /// <summary>求值为 CLR 值（null/bool/string/long/double）。</summary>
    public object? Evaluate(AiExpressionNode node, AiValueResolver resolve)
        => node switch
        {
            AiLiteralNode literal => literal.Value,
            AiVariablePathNode path => resolve(path),
            AiFunctionCallNode call => InvokeFunction(call, resolve),
            AiUnaryNode unary => EvaluateUnary(unary, resolve),
            AiBinaryNode binary => EvaluateBinary(binary, resolve),
            _ => throw new ArgumentOutOfRangeException(nameof(node))
        };

    /// <summary>收集表达式引用的根标识符与函数名（编译期校验用）。</summary>
    public static (IReadOnlySet<string> Roots, IReadOnlySet<string> Functions) CollectReferences(AiExpressionNode node)
    {
        var roots = new HashSet<string>(StringComparer.Ordinal);
        var functions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Visit(node, roots, functions);
        return (roots, functions);
    }

    private static void Visit(AiExpressionNode node, ISet<string> roots, ISet<string> functions)
    {
        switch (node)
        {
            case AiVariablePathNode path:
                roots.Add(path.Root);
                break;
            case AiFunctionCallNode call:
                functions.Add(call.Name);
                foreach (var argument in call.Arguments)
                {
                    Visit(argument, roots, functions);
                }

                break;
            case AiUnaryNode unary:
                Visit(unary.Operand, roots, functions);
                break;
            case AiBinaryNode binary:
                Visit(binary.Left, roots, functions);
                Visit(binary.Right, roots, functions);
                break;
        }
    }

    private object? InvokeFunction(AiFunctionCallNode call, AiValueResolver resolve)
    {
        var implementation = AiExpressionFunctions.Find(call.Name);
        if (implementation is null)
        {
            throw new AiExpressionException(Api.Contracts.Ai.AiWorkflowCompileCodes.ConditionReferenceUnknown,
                $"未声明的只读函数：{call.Name}");
        }

        var arguments = new object?[call.Arguments.Count];
        for (var index = 0; index < call.Arguments.Count; index++)
        {
            arguments[index] = Evaluate(call.Arguments[index], resolve);
        }

        return implementation(arguments, _timeProvider);
    }

    private object? EvaluateUnary(AiUnaryNode unary, AiValueResolver resolve)
    {
        var operand = Evaluate(unary.Operand, resolve);
        if (unary.Operator == "!")
        {
            return !IsTruthy(operand);
        }

        if (unary.Operator != "-")
        {
            throw new ArgumentOutOfRangeException(nameof(unary));
        }

        // 整数取负保持 long，避免条件/算术里出现不必要的浮点化
        if (operand is long integer)
        {
            return -integer;
        }

        return -AiExpressionFunctions.AsNumber(operand);
    }

    private object? EvaluateBinary(AiBinaryNode binary, AiValueResolver resolve)
    {
        if (binary.Operator is "&&" or "||")
        {
            var left = IsTruthy(Evaluate(binary.Left, resolve));
            if (binary.Operator == "&&")
            {
                return left && IsTruthy(Evaluate(binary.Right, resolve));
            }

            return left || IsTruthy(Evaluate(binary.Right, resolve));
        }

        var leftValue = Evaluate(binary.Left, resolve);
        var rightValue = Evaluate(binary.Right, resolve);
        return binary.Operator switch
        {
            "==" => AreEqual(leftValue, rightValue),
            "!=" => !AreEqual(leftValue, rightValue),
            "<" or "<=" or ">" or ">=" => Compare(binary.Operator, leftValue, rightValue),
            "+" => Add(leftValue, rightValue),
            "-" => Subtract(leftValue, rightValue),
            "*" => Multiply(leftValue, rightValue),
            "/" => Divide(leftValue, rightValue),
            "%" => Modulo(leftValue, rightValue),
            _ => throw new ArgumentOutOfRangeException(nameof(binary))
        };
    }

    /// <summary>真值判定：null 为假、数值非零为真、字符串非空为真、集合非空为真。</summary>
    public static bool IsTruthy(object? value) => value switch
    {
        null => false,
        bool flag => flag,
        long integer => integer != 0,
        double real => real != 0,
        string text => text.Length > 0,
        IReadOnlyList<object?> list => list.Count > 0,
        _ => true
    };

    internal static bool AreEqual(object? left, object? right)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        if (IsNumeric(left) && IsNumeric(right))
        {
            return Math.Abs(AiExpressionFunctions.AsNumber(left) - AiExpressionFunctions.AsNumber(right)) < 1e-9;
        }

        if (left is bool leftBool && right is bool rightBool)
        {
            return leftBool == rightBool;
        }

        return string.Equals(AiExpressionFunctions.AsString(left), AiExpressionFunctions.AsString(right),
            StringComparison.OrdinalIgnoreCase);
    }

    private static bool Compare(string op, object? left, object? right)
    {
        var result = IsNumeric(left) && IsNumeric(right)
            ? Math.Sign(AiExpressionFunctions.AsNumber(left) - AiExpressionFunctions.AsNumber(right))
            : string.Compare(AiExpressionFunctions.AsString(left), AiExpressionFunctions.AsString(right),
                StringComparison.OrdinalIgnoreCase);
        return op switch
        {
            "<" => result < 0,
            "<=" => result <= 0,
            ">" => result > 0,
            _ => result >= 0
        };
    }

    private static object Add(object? left, object? right)
    {
        if (left is string || right is string)
        {
            return AiExpressionFunctions.AsString(left) + AiExpressionFunctions.AsString(right);
        }

        if (left is long && right is long)
        {
            return (long)left + (long)right;
        }

        return AiExpressionFunctions.AsNumber(left) + AiExpressionFunctions.AsNumber(right);
    }

    private static object Subtract(object? left, object? right)
    {
        if (BothIntegral(left, right))
        {
            return (long)left! - (long)right!;
        }

        return AiExpressionFunctions.AsNumber(left) - AiExpressionFunctions.AsNumber(right);
    }

    private static object Multiply(object? left, object? right)
    {
        if (BothIntegral(left, right))
        {
            return (long)left! * (long)right!;
        }

        return AiExpressionFunctions.AsNumber(left) * AiExpressionFunctions.AsNumber(right);
    }

    private static object Divide(object? left, object? right)
    {
        var divisor = AiExpressionFunctions.AsNumber(right);
        if (divisor == 0)
        {
            throw new AiExpressionException(Api.Contracts.Ai.AiWorkflowCompileCodes.ConditionSyntax, "除数为 0");
        }

        if (BothIntegral(left, right))
        {
            return (long)left! / (long)right!;
        }

        return AiExpressionFunctions.AsNumber(left) / divisor;
    }

    private static object Modulo(object? left, object? right)
    {
        var divisor = AiExpressionFunctions.AsNumber(right);
        if (divisor == 0)
        {
            throw new AiExpressionException(Api.Contracts.Ai.AiWorkflowCompileCodes.ConditionSyntax, "模运算除数为 0");
        }

        if (BothIntegral(left, right))
        {
            return (long)left! % (long)right!;
        }

        return AiExpressionFunctions.AsNumber(left) % divisor;
    }

    private static bool IsNumeric(object? value) => value is long or double;

    private static bool BothIntegral(object? left, object? right) => left is long && right is long;
}
