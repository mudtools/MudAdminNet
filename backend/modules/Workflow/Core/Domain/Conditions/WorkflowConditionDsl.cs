using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.Workflow.Domain.Conditions;

/// <summary>
/// 内置条件 DSL：<c>&lt;type&gt;@@&lt;变量&gt;|&lt;值&gt;</c> 分发与类型化比较。
/// type ∈ eq/ne/gt/ge/lt/le/like/notLike；condition-v1 走结构化 AST，spel/snel/default 走表达式求值。
/// </summary>
internal static class WorkflowConditionDsl
{
    /// <summary>求值条件；condition 为空返回 true</summary>
    internal static bool Evaluate(string? condition, IReadOnlyDictionary<string, object?>? variables,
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
            return WorkflowConditionValueConverter.EvaluateBoolean(text, variables, beans);
        }

        var type = text[..separator].Trim();
        var body = text[(separator + 2)..].Trim();
        return type.ToLowerInvariant() switch
        {
            "condition-v1" => WorkflowConditionAst.Parse(text).Evaluate(variables),
            "eq" or "ne" or "like" or "notlike" or "gt" or "ge" or "lt" or "le"
                => CompareTyped(body, variables, type.ToLowerInvariant()),
            "spel" or "snel" or "default" => WorkflowConditionValueConverter.EvaluateBoolean(body, variables, beans),
            _ => throw new DomainException($"不支持的条件表达式类型[{type}]")
        };
    }

    internal static bool CompareTyped(string body, IReadOnlyDictionary<string, object?>? variables,
        string conditionOperator)
    {
        var (name, expected) = SplitBody(body);
        var key = name.TrimStart('#', '$');
        if (!WorkflowConditionPath.TryParse(key, out var path))
        {
            return false;
        }
        if (string.Equals(path.Root, WorkflowConditionPath.FormDataRoot, StringComparison.Ordinal))
        {
            return path.TryResolve(variables, out var raw)
                   && WorkflowConditionValue.FromObject(raw).Compare(conditionOperator,
                       WorkflowConditionValue.ParseExpected(expected, WorkflowConditionValue.FromObject(raw)));
        }

        var actual = VariableText(variables, key);
        if (actual is null)
        {
            return false;
        }
        return conditionOperator switch
        {
            "eq" => string.Equals(actual, expected, StringComparison.Ordinal),
            "ne" => !string.Equals(actual, expected, StringComparison.Ordinal),
            "like" => actual.Contains(expected, StringComparison.Ordinal),
            "notlike" => !actual.Contains(expected, StringComparison.Ordinal),
            _ when TryNumber(actual, out var left) && TryNumber(expected, out var right)
                => conditionOperator switch
                {
                    "gt" => left > right,
                    "ge" => left >= right,
                    "lt" => left < right,
                    _ => left <= right
                },
            _ => false
        };
    }

    /// <summary>读取顶层标量变量的文本形式（嵌套路径不参与 DSL 比较）</summary>
    internal static string? VariableText(IReadOnlyDictionary<string, object?>? variables, string name)
    {
        var key = name.TrimStart('#', '$');
        return variables is not null && WorkflowConditionPath.TryParse(key, out var path)
               && path.Segments.Count == 0 && path.TryResolve(variables, out var value)
            ? WorkflowConditionValueConverter.Text(value)
            : null;
    }

    internal static (string Name, string Value) SplitBody(string body)
    {
        var index = body.IndexOf('|');
        if (index < 0)
        {
            throw new DomainException($"条件表达式格式应为[变量|值]，实际为[{body}]");
        }
        return (body[..index].Trim(), body[(index + 1)..].Trim());
    }

    private static bool TryNumber(object? value, out decimal number)
        => WorkflowConditionValueConverter.TryNumber(value, out number);
}
