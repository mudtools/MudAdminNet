using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

// 规则器分块：公式计算执行与依赖排序（ApplyCalculations）。
public static partial class WorkflowFormRuleValidator
{
    /// <summary>公式引用与循环校验：引用必须是同层字段、不能自引用、不能成环</summary>
    private static void ValidateCalculationGraph(JsonElement rule)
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

        using var document = ParseDocument(json);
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
                variables[key] = NormalizeControlValue(value);
            }
            var references = WorkflowCondition.ExtractReferences(definition.Expression);
            if (references.Any(reference =>
                    !variables.TryGetValue(reference, out var value) || IsEmpty(value)))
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
                && !IsEmpty(submitted) && !FormulaEquals(submitted, result))
            {
                throw new DomainException($"字段 {definition.Field} 的公式计算结果与提交值不一致");
            }
            data[definition.Field] = result;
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
        var left = NormalizeControlValue(submitted);
        var right = NormalizeControlValue(calculated);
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

    private static bool IsValidTrigger(JsonElement trigger) => trigger.ValueKind switch
    {
        JsonValueKind.String => ValidateTriggers.Contains(trigger.GetString()!),
        JsonValueKind.Array => trigger.GetArrayLength() > 0 && trigger.EnumerateArray().All(item =>
            item.ValueKind == JsonValueKind.String && ValidateTriggers.Contains(item.GetString()!)),
        _ => false
    };

    private static decimal? ReadNumber(JsonElement entry, string name, string label)
    {
        if (!entry.TryGetProperty(name, out var element))
        {
            return null;
        }
        if (element.ValueKind != JsonValueKind.Number || !element.TryGetDecimal(out var value))
        {
            throw new DomainException($"字段 {label} 的校验 {name} 必须是数字");
        }
        return value;
    }

    private static bool IsForbidden(string key)
        => ForbiddenKeys.Contains(key) || key.StartsWith("on", StringComparison.OrdinalIgnoreCase);

    private static void ValidateForbiddenDeep(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    if (IsForbidden(property.Name))
                    {
                        throw new DomainException($"控件属性不允许使用 {property.Name}");
                    }
                    ValidateForbiddenDeep(property.Value);
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    ValidateForbiddenDeep(item);
                }
                break;
        }
    }

    private static string FieldOf(JsonElement node)
        => node.TryGetProperty("field", out var field) && field.ValueKind == JsonValueKind.String
            ? field.GetString()!
            : node.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String
                ? type.GetString()!
                : "unknown";
}
