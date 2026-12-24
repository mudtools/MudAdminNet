using System.Globalization;

namespace MudAdmin.Modules.AiOrchestration.Expressions;

/// <summary>
/// 表达式/模板只读函数白名单（FR-A.7）：只做字符串、集合与数值的纯函数变换，不访问外部状态。
/// 新增函数必须同步前端说明文案；禁止加入 IO/时间戳/随机等非确定函数（<c>date</c> 由注入的 <c>TimeProvider</c> 提供当前值）。
/// </summary>
public static class AiExpressionFunctions
{
    /// <summary>按名称取实现；未知名称返回 null（编译器据此拒绝引用）。</summary>
    public static Func<IReadOnlyList<object?>, TimeProvider, object?>? Find(string name)
        => name.ToLowerInvariant() switch
        {
            "upper" => Args1(static value => AsString(value).ToUpperInvariant()),
            "lower" => Args1(static value => AsString(value).ToLowerInvariant()),
            "trim" => Args1(static value => AsString(value).Trim()),
            "length" => Args1(value => (long)(value switch
            {
                string text => text.Length,
                IReadOnlyList<object?> list => list.Count,
                null => 0,
                _ => AsString(value).Length
            })),
            "abs" => Args1(value => Math.Abs(AsNumber(value))),
            "round" => Args1(value => (long)Math.Round(AsNumber(value), MidpointRounding.AwayFromZero)),
            "contains" => Args2((haystack, needle) => AsString(haystack).Contains(AsString(needle), StringComparison.OrdinalIgnoreCase)),
            "startswith" => Args2((left, right) => AsString(left).StartsWith(AsString(right), StringComparison.OrdinalIgnoreCase)),
            "endswith" => Args2((left, right) => AsString(left).EndsWith(AsString(right), StringComparison.OrdinalIgnoreCase)),
            "join" => (args, _) =>
            {
                // join(separator, value)：value 为数组或单值
                if (args.Count == 0)
                {
                    return string.Empty;
                }

                var separator = args.Count > 1 ? AsString(args[0]) : ",";
                var value = args.Count > 1 ? args[1] : args[0];
                return value is IReadOnlyList<object?> list
                    ? string.Join(separator, list.Select(AsString))
                    : AsString(value);
            },
            "date" => (args, timeProvider) =>
            {
                var format = args.Count > 0 ? AsString(args[0]) : "yyyy-MM-dd";
                return timeProvider.GetUtcNow().UtcDateTime.ToString(format, CultureInfo.InvariantCulture);
            },
            "today" => (_, timeProvider) => timeProvider.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            _ => null
        };

    /// <summary>全部合法函数名（编译期校验与前端提示共用）。</summary>
    public static readonly IReadOnlyList<string> Names =
    [
        "upper", "lower", "trim", "length", "abs", "round",
        "contains", "startswith", "endswith", "join", "date", "today"
    ];

    private static Func<IReadOnlyList<object?>, TimeProvider, object?> Args1(Func<object?, object?> transform)
        => (args, _) => args.Count == 1 ? transform(args[0]) : throw new AiExpressionException(
            Api.Contracts.Ai.AiWorkflowCompileCodes.ConditionSyntax, $"函数需要 1 个参数，实际 {args.Count} 个");

    private static Func<IReadOnlyList<object?>, TimeProvider, object?> Args2(Func<object?, object?, object?> transform)
        => (args, _) => args.Count == 2 ? transform(args[0], args[1]) : throw new AiExpressionException(
            Api.Contracts.Ai.AiWorkflowCompileCodes.ConditionSyntax, $"函数需要 2 个参数，实际 {args.Count} 个");

    internal static string AsString(object? value) => value switch
    {
        null => string.Empty,
        string text => text,
        bool flag => flag ? "true" : "false",
        long integer => integer.ToString(CultureInfo.InvariantCulture),
        double real => real.ToString("G9", CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty
    };

    internal static double AsNumber(object? value) => value switch
    {
        long integer => integer,
        double real => real,
        string text when double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
        bool flag => flag ? 1 : 0,
        _ => throw new AiExpressionException(Api.Contracts.Ai.AiWorkflowCompileCodes.ConditionSyntax,
            $"无法把 {Describe(value)} 当作数值参与运算")
    };

    internal static string Describe(object? value) => value switch
    {
        null => "null",
        string text => $"\"{text}\"",
        _ => value.GetType().Name
    };
}
