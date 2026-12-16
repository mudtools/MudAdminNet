using System.Globalization;
using System.Text.Json;

using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Forms.Validation;

/// <summary>
/// 表单公式规则：公式引用图与循环校验、公式配置形状校验、按依赖顺序重算。
/// </summary>
public static class WorkflowFormCalculationEngine
{
    /// <summary>公式配置条目允许的键（词表见共享清单 calculate 段）</summary>
    internal static readonly HashSet<string> CalculationKeys = new(StringComparer.Ordinal)
    {
        "expr", "strict"
    };

    /// <summary>支持公式的计算字段类型：标量控件；布局/附件/数组容器一律拒绝</summary>
    internal static readonly HashSet<string> NonCalculableTypes = new(StringComparer.Ordinal)
    {
        "upload", "group", "subForm", "checkbox", "slider",
        "fcRow", "col", "div", "fcTitle", "aDivider", "aAlert"
    };

    /// <summary>公式引用与循环校验：引用必须是同层字段、不能自引用、不能成环</summary>
    internal static void ValidateCalculationGraph(JsonElement rule)
    {
        var fields = new HashSet<string>(StringComparer.Ordinal);
        var calculations = new Dictionary<string, FormulaDefinition>(StringComparer.Ordinal);
        CollectCalculationNodes(rule, fields, calculations);
        if (calculations.Count == 0)
        {
            return;
        }

        var references = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
        foreach (var definition in calculations.Values)
        {
            var current = WorkflowCondition.ExtractReferences(definition.Expression);
            foreach (var reference in current)
            {
                if (string.Equals(reference, definition.Field, StringComparison.Ordinal))
                {
                    throw new DomainException($"字段 {definition.Field} 的公式不能引用自身");
                }
                if (!fields.Contains(reference))
                {
                    throw new DomainException($"字段 {definition.Field} 的公式引用了不存在的字段 {reference}");
                }
            }
            references[definition.Field] = current;
        }

        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in calculations.Keys)
        {
            Visit(field);
        }

        void Visit(string field)
        {
            if (visited.Contains(field) || !calculations.ContainsKey(field))
            {
                return;
            }
            if (!visiting.Add(field))
            {
                throw new DomainException($"字段 {field} 的公式存在循环引用");
            }
            foreach (var reference in references[field])
            {
                Visit(reference);
            }
            visiting.Remove(field);
            visited.Add(field);
        }
    }

    /// <summary>
    /// 服务端公式重算（发起与办理共用）：按依赖顺序计算，引用字段缺失或为空时清除目标值；
    /// strict 模式下提交值必须与重算值一致；隐藏字段不参与重算，也不会被重新写回。
    /// </summary>
    public static void ApplyCalculations(string? json, Dictionary<string, object?>? data,
        IReadOnlyCollection<string>? hiddenFields = null)
    {
        if (data is null || string.IsNullOrWhiteSpace(json))
        {
            return;
        }

        using var document = WorkflowFormValueRules.ParseDocument(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("rule", out var rule)
            || rule.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var fields = new HashSet<string>(StringComparer.Ordinal);
        var calculations = new Dictionary<string, FormulaDefinition>(StringComparer.Ordinal);
        CollectCalculationNodes(rule, fields, calculations);
        if (calculations.Count == 0)
        {
            return;
        }

        var hidden = new HashSet<string>(hiddenFields ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var definition in OrderCalculations(calculations))
        {
            if (hidden.Contains(definition.Field))
            {
                continue;
            }

            var variables = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var (key, value) in data)
            {
                variables[key] = WorkflowFormValueRules.NormalizeControlValue(value);
            }
            var references = WorkflowCondition.ExtractReferences(definition.Expression);
            if (references.Any(reference =>
                    !variables.TryGetValue(reference, out var value) || WorkflowFormValueRules.IsEmpty(value)))
            {
                data.Remove(definition.Field);
                continue;
            }

            object? result;
            try
            {
                result = WorkflowCondition.EvaluateValue(definition.Expression, variables);
            }
            catch (DomainException error)
            {
                throw new DomainException($"字段 {definition.Field} 的公式计算失败：{error.Message}");
            }
            if (result is null)
            {
                data.Remove(definition.Field);
                continue;
            }
            if (definition.Strict && data.TryGetValue(definition.Field, out var submitted)
                && !WorkflowFormValueRules.IsEmpty(submitted) && !FormulaEquals(submitted, result))
            {
                throw new DomainException($"字段 {definition.Field} 的公式计算结果与提交值不一致");
            }
            data[definition.Field] = result;
        }
    }

    /// <summary>
    /// 公式配置形状校验：只允许 expr/strict，表达式走与条件求值相同的语法子集。
    /// </summary>
    internal static void ValidateCalculate(JsonElement calculate, string field)
    {
        if (calculate.ValueKind != JsonValueKind.Object)
        {
            throw new DomainException($"字段 {field} 的 calculate 必须是对象");
        }
        foreach (var property in calculate.EnumerateObject())
        {
            if (!CalculationKeys.Contains(property.Name))
            {
                throw new DomainException($"字段 {field} 的 calculate 包含未允许的键 {property.Name}");
            }
        }
        if (!calculate.TryGetProperty("expr", out var expressionElement)
            || expressionElement.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(expressionElement.GetString()))
        {
            throw new DomainException($"字段 {field} 的公式表达式不能为空");
        }
        var expression = expressionElement.GetString()!.Trim();
        if (expression.Length > WorkflowFormRuleValidator.MaxExpressionLength)
        {
            throw new DomainException(
                $"字段 {field} 的公式表达式超过 {WorkflowFormRuleValidator.MaxExpressionLength} 个字符");
        }
        if (expression.Contains('@', StringComparison.Ordinal))
        {
            throw new DomainException($"字段 {field} 的公式表达式不支持 Bean 调用");
        }
        try
        {
            WorkflowCondition.ValidateExpression(expression);
        }
        catch (DomainException error)
        {
            throw new DomainException($"字段 {field} 的公式表达式非法：{error.Message}");
        }
        if (calculate.TryGetProperty("strict", out var strict)
            && strict.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new DomainException($"字段 {field} 的 calculate.strict 必须是布尔值");
        }
    }

    private static void CollectCalculationNodes(JsonElement nodes, HashSet<string> fields,
        Dictionary<string, FormulaDefinition> calculations)
    {
        foreach (var node in nodes.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
            {
                CollectCalculationNodes(children, fields, calculations);
            }
            if (!node.TryGetProperty("field", out var fieldElement)
                || fieldElement.ValueKind != JsonValueKind.String)
            {
                continue;
            }
            var field = fieldElement.GetString()!;
            fields.Add(field);
            if (!node.TryGetProperty("calculate", out var calculate)
                || calculate.ValueKind != JsonValueKind.Object
                || !calculate.TryGetProperty("expr", out var expression)
                || expression.ValueKind != JsonValueKind.String)
            {
                continue;
            }
            var strict = calculate.TryGetProperty("strict", out var strictElement)
                         && strictElement.ValueKind == JsonValueKind.True;
            calculations[field] = new FormulaDefinition(field, expression.GetString()!, strict);
        }
    }

    private static List<FormulaDefinition> OrderCalculations(
        Dictionary<string, FormulaDefinition> calculations)
    {
        var ordered = new List<FormulaDefinition>();
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in calculations.Values)
        {
            Visit(definition);
        }
        return ordered;

        void Visit(FormulaDefinition definition)
        {
            if (visited.Contains(definition.Field))
            {
                return;
            }
            if (!visiting.Add(definition.Field))
            {
                throw new DomainException($"字段 {definition.Field} 的公式存在循环引用");
            }
            foreach (var reference in WorkflowCondition.ExtractReferences(definition.Expression))
            {
                if (calculations.TryGetValue(reference, out var dependency))
                {
                    Visit(dependency);
                }
            }
            visiting.Remove(definition.Field);
            visited.Add(definition.Field);
            ordered.Add(definition);
        }
    }

    private static bool FormulaEquals(object? submitted, object? calculated)
    {
        var left = WorkflowFormValueRules.NormalizeControlValue(submitted);
        var right = WorkflowFormValueRules.NormalizeControlValue(calculated);
        if (left is null || right is null)
        {
            return left is null && right is null;
        }
        if (TryFormulaNumber(left, out var leftNumber) && TryFormulaNumber(right, out var rightNumber))
        {
            return leftNumber == rightNumber;
        }
        if (left is bool leftFlag && right is bool rightFlag)
        {
            return leftFlag == rightFlag;
        }
        return string.Equals(left as string, right as string, StringComparison.Ordinal);
    }

    private static bool TryFormulaNumber(object? value, out decimal number)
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

    private sealed record FormulaDefinition(string Field, string Expression, bool Strict);
}
