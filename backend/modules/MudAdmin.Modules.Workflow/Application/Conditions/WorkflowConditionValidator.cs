using System.Globalization;
using System.Text.Json;

using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Domain.Conditions;

namespace MudAdmin.Modules.Workflow.Application.Conditions;

/// <summary>基于字段描述符的条件语义校验；远程来源只检查登记，不拉取选项。</summary>
public sealed class WorkflowConditionValidator(
    IDictService dictionaries,
    IEnumerable<IRemoteOptionSource> remoteSources)
{
    private readonly IRemoteOptionSource[] _remoteSources = remoteSources.ToArray();

    private static readonly WorkflowFieldDescriptor[] SystemFields =
    [
        SystemField(WorkflowConstants.BusinessId, WorkflowFieldValueTypes.String),
        SystemField(WorkflowConstants.Initiator, WorkflowFieldValueTypes.Number),
        SystemField(WorkflowConstants.InitiatorDeptId, WorkflowFieldValueTypes.Number)
    ];

    public async Task<IReadOnlyList<WorkflowValidationIssue>> ValidateAsync(string? condition,
        IReadOnlyList<WorkflowFieldDescriptor> fields, string? stepId = null, string? branchId = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(condition))
        {
            return [];
        }
        var cache = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        try
        {
            if (WorkflowConditionAst.IsEnvelope(condition))
            {
                var issues = new List<WorkflowValidationIssue>();
                await WalkAsync(WorkflowConditionAst.Parse(condition), fields, stepId, branchId, issues, cache, ct);
                return issues;
            }
            return await ValidateLegacyAsync(condition, fields, stepId, branchId, cache, ct);
        }
        catch (Exception ex) when (ex is DomainException or FormatException or OverflowException)
        {
            return [WorkflowValidationIssue.Error($"条件表达式无法解析或校验：{ex.Message}",
                stepId, branchId, "condition")];
        }
    }

    private async Task WalkAsync(WorkflowConditionAst ast, IReadOnlyList<WorkflowFieldDescriptor> fields,
        string? stepId, string? branchId, List<WorkflowValidationIssue> issues,
        Dictionary<string, HashSet<string>> cache, CancellationToken ct)
    {
        if (ast is WorkflowConditionGroup group)
        {
            foreach (var child in group.Children)
            {
                await WalkAsync(child, fields, stepId, branchId, issues, cache, ct);
            }
            return;
        }
        if (ast is WorkflowConditionCompare compare)
        {
            await ValidateCompareAsync(compare, fields, stepId, branchId, issues, cache, ct);
        }
    }

    private async Task ValidateCompareAsync(WorkflowConditionCompare compare,
        IReadOnlyList<WorkflowFieldDescriptor> fields, string? stepId, string? branchId,
        List<WorkflowValidationIssue> issues, Dictionary<string, HashSet<string>> cache, CancellationToken ct)
    {
        if (FindField(compare.Field, fields) is not { } descriptor)
        {
            issues.Add(UnknownField(compare.Field, stepId, branchId));
            return;
        }
        if (!CheckDescriptor(descriptor, compare.Field, stepId, branchId, issues))
        {
            return;
        }
        if (!descriptor.AllowedOperators.Contains(compare.Operator, StringComparer.Ordinal))
        {
            issues.Add(UnsupportedOperator(descriptor, compare.Operator, compare.Field, stepId, branchId));
        }
        var expected = WorkflowConditionValue.FromJson(compare.Value);
        if (!TypeMatches(descriptor, compare.Operator, expected, out var error))
        {
            issues.Add(WorkflowValidationIssue.Error($"条件字段 [{descriptor.Path}] {error}",
                stepId, branchId, compare.Field));
            return;
        }
        await ValidateOptionsAsync(descriptor, compare.Operator, expected, issues, cache, stepId, branchId, ct);
    }

    private async Task<IReadOnlyList<WorkflowValidationIssue>> ValidateLegacyAsync(string condition,
        IReadOnlyList<WorkflowFieldDescriptor> fields, string? stepId, string? branchId,
        Dictionary<string, HashSet<string>> cache, CancellationToken ct)
    {
        WorkflowCondition.Validate(condition);
        var separator = condition.IndexOf("@@", StringComparison.Ordinal);
        if (separator < 0)
        {
            return await ValidateExpressionAsync(condition, fields, stepId, branchId, cache, ct);
        }
        var mode = condition[..separator].Trim().ToLowerInvariant();
        var body = condition[(separator + 2)..].Trim();
        if (mode is "spel" or "snel" or "default")
        {
            return await ValidateExpressionAsync(body, fields, stepId, branchId, cache, ct);
        }
        if (mode is not ("eq" or "ne" or "like" or "notlike" or "gt" or "ge" or "lt" or "le"))
        {
            return [];
        }
        var split = body.IndexOf('|');
        if (split < 0)
        {
            return [WorkflowValidationIssue.Error("条件 DSL 必须使用 变量|值 格式", stepId, branchId, "condition")];
        }
        var reference = body[..split].Trim().TrimStart('#', '$');
        if (FindField(reference, fields) is not { } descriptor)
        {
            return [UnknownField(reference, stepId, branchId)];
        }
        var issues = new List<WorkflowValidationIssue>();
        if (!CheckDescriptor(descriptor, reference, stepId, branchId, issues))
        {
            return issues;
        }
        var op = mode == "notlike" ? WorkflowConditionOperators.NotLike : mode;
        if (!descriptor.AllowedOperators.Contains(op, StringComparer.Ordinal))
        {
            issues.Add(UnsupportedOperator(descriptor, op, reference, stepId, branchId));
        }
        if (ParseLegacyExpected(descriptor, body[(split + 1)..].Trim()) is not { } expected)
        {
            issues.Add(WorkflowValidationIssue.Error($"条件字段 [{descriptor.Path}] 的右值类型不正确",
                stepId, branchId, reference));
            return issues;
        }
        if (!TypeMatches(descriptor, op, expected, out var error))
        {
            issues.Add(WorkflowValidationIssue.Error($"条件字段 [{descriptor.Path}] {error}",
                stepId, branchId, reference));
        }
        await ValidateOptionsAsync(descriptor, op, expected, issues, cache, stepId, branchId, ct);
        return issues;
    }

    private async Task<IReadOnlyList<WorkflowValidationIssue>> ValidateExpressionAsync(string expression,
        IReadOnlyList<WorkflowFieldDescriptor> fields, string? stepId, string? branchId,
        Dictionary<string, HashSet<string>> cache, CancellationToken ct)
    {
        var analysis = WorkflowCondition.AnalyzeExpression(expression);
        var issues = new List<WorkflowValidationIssue>();
        if (analysis.Operands.Any(operand => operand.Dynamic))
        {
            issues.Add(WorkflowValidationIssue.Error("条件表达式包含无法静态校验的动态 Bean 调用",
                stepId, branchId, "condition"));
        }
        var descriptors = new Dictionary<string, WorkflowFieldDescriptor>(StringComparer.Ordinal);
        foreach (var reference in analysis.References.Distinct(StringComparer.Ordinal))
        {
            if (FindField(reference, fields) is not { } descriptor)
            {
                issues.Add(UnknownField(reference, stepId, branchId));
                continue;
            }
            descriptors[reference] = descriptor;
            _ = CheckDescriptor(descriptor, reference, stepId, branchId, issues);
        }
        foreach (var comparison in analysis.Comparisons)
        {
            if (comparison.Left.Dynamic || comparison.Right.Dynamic)
            {
                issues.Add(WorkflowValidationIssue.Error("条件表达式包含无法静态校验的动态 Bean 调用",
                    stepId, branchId, "condition"));
                continue;
            }
            var left = comparison.Left.Reference is { } leftRef ? descriptors.GetValueOrDefault(leftRef) : null;
            var right = comparison.Right.Reference is { } rightRef ? descriptors.GetValueOrDefault(rightRef) : null;
            var descriptor = left ?? right;
            if (descriptor is null)
            {
                ValidateLiteralComparison(comparison, issues, stepId, branchId);
                continue;
            }
            var reference = left?.Path ?? right!.Path;
            if (!descriptor.AllowedOperators.Contains(comparison.Operator, StringComparer.Ordinal))
            {
                issues.Add(UnsupportedOperator(descriptor, comparison.Operator, reference, stepId, branchId));
            }
            if (left is not null && right is not null)
            {
                if (left.ValueType != right.ValueType)
                {
                    issues.Add(WorkflowValidationIssue.Error("条件表达式两侧字段的值类型不同",
                        stepId, branchId, reference));
                }
                continue;
            }
            var literal = left is null ? comparison.Left : comparison.Right;
            WorkflowConditionValue? expected = ValueFromExpression(literal);
            if (expected is not null
                && !TypeMatches(descriptor, comparison.Operator, expected, out var error))
            {
                issues.Add(WorkflowValidationIssue.Error($"条件字段 [{descriptor.Path}] {error}",
                    stepId, branchId, reference));
            }
            if (expected is not null)
            {
                await ValidateOptionsAsync(descriptor, comparison.Operator, expected, issues, cache,
                    stepId, branchId, ct);
            }
        }
        return issues;
    }

    private static void ValidateLiteralComparison(WorkflowCondition.ExpressionComparison comparison,
        List<WorkflowValidationIssue> issues, string? stepId, string? branchId)
    {
        if (comparison.Left.Kind == WorkflowCondition.ExpressionValueKind.String
            && comparison.Right.Kind is not (WorkflowCondition.ExpressionValueKind.String or WorkflowCondition.ExpressionValueKind.Unknown)
            || comparison.Right.Kind == WorkflowCondition.ExpressionValueKind.String
            && comparison.Left.Kind is not (WorkflowCondition.ExpressionValueKind.String or WorkflowCondition.ExpressionValueKind.Unknown)
            || comparison.Operator is "gt" or "ge" or "lt" or "le"
            && (comparison.Left.Kind is not (WorkflowCondition.ExpressionValueKind.Number or WorkflowCondition.ExpressionValueKind.Unknown)
                || comparison.Right.Kind is not (WorkflowCondition.ExpressionValueKind.Number or WorkflowCondition.ExpressionValueKind.Unknown)))
        {
            issues.Add(WorkflowValidationIssue.Error("条件表达式的比较值与运算符类型不匹配",
                stepId, branchId, "condition"));
        }
    }

    private static WorkflowConditionValue? ValueFromExpression(WorkflowCondition.ExpressionParser.Value operand) => operand.Kind switch
    {
        WorkflowCondition.ExpressionValueKind.Null => new(WorkflowConditionValueKind.Null, null),
        WorkflowCondition.ExpressionValueKind.Boolean => new(WorkflowConditionValueKind.Boolean, operand.Raw is true),
        WorkflowCondition.ExpressionValueKind.Number when TryDecimal(operand.Raw, out var number) => WorkflowConditionValue.Number(number),
        WorkflowCondition.ExpressionValueKind.String => new(WorkflowConditionValueKind.Text, operand.Raw?.ToString() ?? string.Empty),
        _ => null
    };

    private static bool TryDecimal(object? value, out decimal number)
    {
        number = 0;
        if (value is decimal typed)
        {
            number = typed;
            return true;
        }
        return value is not null && decimal.TryParse(value.ToString(), NumberStyles.Any,
            CultureInfo.InvariantCulture, out number);
    }

    private static WorkflowConditionValue? ParseLegacyExpected(WorkflowFieldDescriptor descriptor, string raw)
        => descriptor.ValueType switch
        {
            WorkflowFieldValueTypes.Number when decimal.TryParse(raw, NumberStyles.Any,
                CultureInfo.InvariantCulture, out var number) => WorkflowConditionValue.Number(number),
            WorkflowFieldValueTypes.Boolean when bool.TryParse(raw, out var flag)
                => new(WorkflowConditionValueKind.Boolean, flag),
            WorkflowFieldValueTypes.Date or WorkflowFieldValueTypes.DateTime
                when DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                => WorkflowConditionValue.Date(date.UtcDateTime),
            WorkflowFieldValueTypes.String or WorkflowFieldValueTypes.User or WorkflowFieldValueTypes.Dept
                => new(WorkflowConditionValueKind.Text, raw),
            _ => null
        };

    private static WorkflowFieldDescriptor? FindField(string reference, IReadOnlyList<WorkflowFieldDescriptor> fields)
    {
        if (!WorkflowConditionPath.TryParse(reference, out var path))
        {
            return null;
        }
        if (string.Equals(path.Root, WorkflowConditionPath.FormDataRoot, StringComparison.Ordinal))
        {
            return fields.FirstOrDefault(field => string.Equals(field.Path, path.SchemaPath, StringComparison.Ordinal));
        }
        return path.Segments.Count == 0
            ? SystemFields.FirstOrDefault(field => string.Equals(field.Path, path.Root, StringComparison.Ordinal))
            : null;
    }

    private static WorkflowFieldDescriptor SystemField(string path, string valueType) => new()
    {
        Field = path,
        Path = path,
        Title = path,
        ControlType = "system",
        ValueType = valueType,
        ValueShape = WorkflowFieldValueShapes.Scalar,
        AllowedOperators = valueType == WorkflowFieldValueTypes.String
            ? ["eq", "ne", "like", "notLike"]
            : ["eq", "ne", "gt", "ge", "lt", "le"],
        Conditionable = true,
        Permissionable = false,
        ServerOwned = true
    };

    private static bool CheckDescriptor(WorkflowFieldDescriptor descriptor, string reference, string? stepId,
        string? branchId, List<WorkflowValidationIssue> issues)
    {
        if (descriptor.Conditionable)
        {
            return true;
        }
        issues.Add(WorkflowValidationIssue.Error(descriptor.UnsupportedReason ?? $"字段 [{descriptor.Path}] 不支持条件",
            stepId, branchId, reference));
        return false;
    }

    private static WorkflowValidationIssue UnknownField(string reference, string? stepId, string? branchId)
        => WorkflowValidationIssue.Error($"条件字段 [{reference}] 未在绑定表单或系统变量中声明",
            stepId, branchId, reference);

    private static WorkflowValidationIssue UnsupportedOperator(WorkflowFieldDescriptor descriptor, string op,
        string reference, string? stepId, string? branchId)
        => WorkflowValidationIssue.Error(
            $"字段 [{descriptor.Path}] 不支持运算符 [{op}]，仅支持 {string.Join('/', descriptor.AllowedOperators)}",
            stepId, branchId, reference);

    private static bool TypeMatches(WorkflowFieldDescriptor descriptor, string op,
        WorkflowConditionValue expected, out string error)
    {
        error = string.Empty;
        var values = expected.Kind == WorkflowConditionValueKind.Array ? expected.Items : [expected];
        if (descriptor.ValueShape == WorkflowFieldValueShapes.MultiSelect)
        {
            if (op is not ("in" or "notIn") || expected.Kind != WorkflowConditionValueKind.Array)
            {
                error = "多值字段必须使用 in/notIn 并提供标量数组";
                return false;
            }
        }
        else if (descriptor.ValueShape == WorkflowFieldValueShapes.Range)
        {
            if (op is not ("between" or "notBetween") || expected.Kind != WorkflowConditionValueKind.Array
                || expected.Items.Count != 2)
            {
                error = "区间字段必须使用 between/notBetween 并提供两个值";
                return false;
            }
        }
        else if (expected.Kind == WorkflowConditionValueKind.Array)
        {
            error = "标量字段的条件值不能是数组";
            return false;
        }
        foreach (var value in values)
        {
            var valid = descriptor.ValueType switch
            {
                WorkflowFieldValueTypes.String => value.Kind == WorkflowConditionValueKind.Text,
                WorkflowFieldValueTypes.Number => value.Kind == WorkflowConditionValueKind.Number,
                WorkflowFieldValueTypes.Boolean => value.Kind == WorkflowConditionValueKind.Boolean,
                WorkflowFieldValueTypes.Date or WorkflowFieldValueTypes.DateTime
                    => value.Kind == WorkflowConditionValueKind.Date
                       || value.Kind == WorkflowConditionValueKind.Text
                       && DateTimeOffset.TryParse(value.ScalarText, CultureInfo.InvariantCulture,
                           DateTimeStyles.None, out _),
                WorkflowFieldValueTypes.User or WorkflowFieldValueTypes.Dept => value.Kind == WorkflowConditionValueKind.Text,
                _ => false
            };
            if (!valid)
            {
                error = $"条件值与字段值类型 {descriptor.ValueType} 不匹配";
                return false;
            }
        }
        return true;
    }

    private async Task ValidateOptionsAsync(WorkflowFieldDescriptor descriptor, string op,
        WorkflowConditionValue expected, List<WorkflowValidationIssue> issues,
        Dictionary<string, HashSet<string>> cache, string? stepId, string? branchId, CancellationToken ct)
    {
        if (descriptor.OptionSource is not { } source || op is not ("eq" or "ne" or "in" or "notIn"))
        {
            return;
        }
        var values = expected.Kind == WorkflowConditionValueKind.Array ? expected.Items : [expected];
        HashSet<string>? allowed = null;
        if (source.Kind == "static")
        {
            allowed = (descriptor.Options ?? [])
                .Where(option => option.Disabled != true)
                .Select(option => WorkflowConditionValue.FromObject(option.Value).ScalarText)
                .ToHashSet(StringComparer.Ordinal);
        }
        else if (source.Kind == "dict")
        {
            if (string.IsNullOrWhiteSpace(source.DictType))
            {
                issues.Add(WorkflowValidationIssue.Error($"字段 [{descriptor.Path}] 的字典选项缺少字典类型",
                    stepId, branchId, descriptor.Path));
                return;
            }
            if (!cache.TryGetValue(source.DictType, out allowed))
            {
                var dict = await dictionaries.GetAllDictAsync(source.DictType, ct);
                allowed = dict.Keys.ToHashSet(StringComparer.Ordinal);
                cache[source.DictType] = allowed;
            }
        }
        else if (source.Kind == "remote")
        {
            if (string.IsNullOrWhiteSpace(source.SourceKey) || !_remoteSources.Any(remote => remote.IsRegistered(source.SourceKey)))
            {
                issues.Add(WorkflowValidationIssue.Error($"远程数据源 [{source.SourceKey}] 未在服务端登记",
                    stepId, branchId, descriptor.Path));
            }
            return;
        }
        else
        {
            issues.Add(WorkflowValidationIssue.Error($"字段 [{descriptor.Path}] 的选项来源 [{source.Kind}] 不受支持",
                stepId, branchId, descriptor.Path));
            return;
        }
        foreach (var value in values)
        {
            if (!allowed.Contains(value.ScalarText))
            {
                issues.Add(WorkflowValidationIssue.Error(
                    $"字段 [{descriptor.Path}] 的条件值 [{value.ScalarText}] 不在允许选项中",
                    stepId, branchId, descriptor.Path));
            }
        }
    }
}
