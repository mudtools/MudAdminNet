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
        SystemField(WorkflowConstants.BusinessId, WorkflowFieldValueTypes.Text),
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

        var session = new ValidationSession(fields, stepId, branchId, ct);
        try
        {
            if (WorkflowConditionAst.IsEnvelope(condition))
            {
                await WalkAsync(WorkflowConditionAst.Parse(condition), session);
                return session.Issues;
            }
            return await ValidateLegacyAsync(condition, session);
        }
        catch (Exception ex) when (ex is DomainException or FormatException or OverflowException)
        {
            return [WorkflowValidationIssue.Error($"条件表达式无法解析或校验：{ex.Message}",
                session.StepId, session.BranchId, "condition")];
        }
    }

    /// <summary>
    /// 条件校验会话：字段目录、步骤/分支定位、问题清单、字典缓存与取消令牌集中传递，
    /// 替代递归树间原样向后传的长参数。
    /// </summary>
    private sealed class ValidationSession(
        IReadOnlyList<WorkflowFieldDescriptor> fields,
        string? stepId,
        string? branchId,
        CancellationToken ct)
    {
        public List<WorkflowValidationIssue> Issues { get; } = [];

        public Dictionary<string, HashSet<string>> Cache { get; } = new(StringComparer.Ordinal);

        public IReadOnlyList<WorkflowFieldDescriptor> Fields => fields;

        public string? StepId => stepId;

        public string? BranchId => branchId;

        public CancellationToken CancellationToken => ct;
    }

    private async Task WalkAsync(WorkflowConditionAst ast, ValidationSession session)
    {
        if (ast is WorkflowConditionGroup group)
        {
            foreach (var child in group.Children)
            {
                await WalkAsync(child, session);
            }
            return;
        }
        if (ast is WorkflowConditionCompare compare)
        {
            await ValidateCompareAsync(compare, session);
        }
    }

    private async Task ValidateCompareAsync(WorkflowConditionCompare compare, ValidationSession session)
    {
        if (FindField(compare.Field, session.Fields) is not { } descriptor)
        {
            session.Issues.Add(UnknownField(compare.Field, session));
            return;
        }
        if (!CheckDescriptor(descriptor, compare.Field, session))
        {
            return;
        }
        if (!descriptor.AllowedOperators.Contains(compare.Operator, StringComparer.Ordinal))
        {
            session.Issues.Add(UnsupportedOperator(descriptor, compare.Operator, compare.Field, session));
        }
        var expected = WorkflowConditionValue.FromJson(compare.Value);
        if (!TypeMatches(descriptor, compare.Operator, expected, out var error))
        {
            session.Issues.Add(WorkflowValidationIssue.Error($"条件字段 [{descriptor.Path}] {error}",
                session.StepId, session.BranchId, compare.Field));
            return;
        }
        await ValidateOptionsAsync(descriptor, compare.Operator, expected, session);
    }

    private async Task<IReadOnlyList<WorkflowValidationIssue>> ValidateLegacyAsync(string condition,
        ValidationSession session)
    {
        WorkflowCondition.Validate(condition);
        var separator = condition.IndexOf("@@", StringComparison.Ordinal);
        if (separator < 0)
        {
            return await ValidateExpressionAsync(condition, session);
        }
        var mode = condition[..separator].Trim().ToLowerInvariant();
        var body = condition[(separator + 2)..].Trim();
        if (mode is "spel" or "snel" or "default")
        {
            return await ValidateExpressionAsync(body, session);
        }
        if (mode is not ("eq" or "ne" or "like" or "notlike" or "gt" or "ge" or "lt" or "le"))
        {
            return [];
        }
        var split = body.IndexOf('|');
        if (split < 0)
        {
            return [WorkflowValidationIssue.Error("条件 DSL 必须使用 变量|值 格式",
                session.StepId, session.BranchId, "condition")];
        }
        var reference = body[..split].Trim().TrimStart('#', '$');
        if (FindField(reference, session.Fields) is not { } descriptor)
        {
            return [UnknownField(reference, session)];
        }
        var issues = session.Issues;
        if (!CheckDescriptor(descriptor, reference, session))
        {
            return issues;
        }
        var op = mode == "notlike" ? WorkflowConditionOperators.NotLike : mode;
        if (!descriptor.AllowedOperators.Contains(op, StringComparer.Ordinal))
        {
            issues.Add(UnsupportedOperator(descriptor, op, reference, session));
        }
        if (ParseLegacyExpected(descriptor, body[(split + 1)..].Trim()) is not { } expected)
        {
            issues.Add(WorkflowValidationIssue.Error($"条件字段 [{descriptor.Path}] 的右值类型不正确",
                session.StepId, session.BranchId, reference));
            return issues;
        }
        if (!TypeMatches(descriptor, op, expected, out var error))
        {
            issues.Add(WorkflowValidationIssue.Error($"条件字段 [{descriptor.Path}] {error}",
                session.StepId, session.BranchId, reference));
        }
        await ValidateOptionsAsync(descriptor, op, expected, session);
        return issues;
    }

    private async Task<IReadOnlyList<WorkflowValidationIssue>> ValidateExpressionAsync(string expression,
        ValidationSession session)
    {
        var analysis = WorkflowCondition.AnalyzeExpression(expression);
        var issues = session.Issues;
        if (analysis.Operands.Any(operand => operand.Dynamic))
        {
            issues.Add(WorkflowValidationIssue.Error("条件表达式包含无法静态校验的动态 Bean 调用",
                session.StepId, session.BranchId, "condition"));
        }
        var descriptors = new Dictionary<string, WorkflowFieldDescriptor>(StringComparer.Ordinal);
        foreach (var reference in analysis.References.Distinct(StringComparer.Ordinal))
        {
            if (FindField(reference, session.Fields) is not { } descriptor)
            {
                issues.Add(UnknownField(reference, session));
                continue;
            }
            descriptors[reference] = descriptor;
            _ = CheckDescriptor(descriptor, reference, session);
        }
        foreach (var comparison in analysis.Comparisons)
        {
            if (comparison.Left.Dynamic || comparison.Right.Dynamic)
            {
                issues.Add(WorkflowValidationIssue.Error("条件表达式包含无法静态校验的动态 Bean 调用",
                    session.StepId, session.BranchId, "condition"));
                continue;
            }
            var left = comparison.Left.Reference is { } leftRef ? descriptors.GetValueOrDefault(leftRef) : null;
            var right = comparison.Right.Reference is { } rightRef ? descriptors.GetValueOrDefault(rightRef) : null;
            var descriptor = left ?? right;
            if (descriptor is null)
            {
                ValidateLiteralComparison(comparison, session);
                continue;
            }
            var reference = left?.Path ?? right!.Path;
            if (!descriptor.AllowedOperators.Contains(comparison.Operator, StringComparer.Ordinal))
            {
                issues.Add(UnsupportedOperator(descriptor, comparison.Operator, reference, session));
            }
            if (left is not null && right is not null)
            {
                if (left.ValueType != right.ValueType)
                {
                    issues.Add(WorkflowValidationIssue.Error("条件表达式两侧字段的值类型不同",
                        session.StepId, session.BranchId, reference));
                }
                continue;
            }
            var literal = left is null ? comparison.Left : comparison.Right;
            WorkflowConditionValue? expected = ValueFromExpression(literal);
            if (expected is not null
                && !TypeMatches(descriptor, comparison.Operator, expected, out var error))
            {
                issues.Add(WorkflowValidationIssue.Error($"条件字段 [{descriptor.Path}] {error}",
                    session.StepId, session.BranchId, reference));
            }
            if (expected is not null)
            {
                await ValidateOptionsAsync(descriptor, comparison.Operator, expected, session);
            }
        }
        return issues;
    }

    private static void ValidateLiteralComparison(ExpressionComparison comparison, ValidationSession session)
    {
        if (comparison.Left.Kind == ExpressionValueKind.String
                && comparison.Right.Kind is not (ExpressionValueKind.String or ExpressionValueKind.Unknown)
                || comparison.Right.Kind == ExpressionValueKind.String
                && comparison.Left.Kind is not (ExpressionValueKind.String or ExpressionValueKind.Unknown)
                || comparison.Operator is "gt" or "ge" or "lt" or "le"
                && (comparison.Left.Kind is not (ExpressionValueKind.Number or ExpressionValueKind.Unknown)
                    || comparison.Right.Kind is not (ExpressionValueKind.Number or ExpressionValueKind.Unknown)))
        {
            session.Issues.Add(WorkflowValidationIssue.Error("条件表达式的比较值与运算符类型不匹配",
                session.StepId, session.BranchId, "condition"));
        }
    }

    private static WorkflowConditionValue? ValueFromExpression(WorkflowConditionExpressionParser.Value operand)
        => operand.Kind switch
        {
            ExpressionValueKind.Null => new(WorkflowConditionValueKind.Null, null),
            ExpressionValueKind.Boolean => new(WorkflowConditionValueKind.Boolean, operand.Raw is true),
            ExpressionValueKind.Number when TryDecimal(operand.Raw, out var number) => WorkflowConditionValue.Number(number),
            ExpressionValueKind.String => new(WorkflowConditionValueKind.Text, operand.Raw?.ToString() ?? string.Empty),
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
            WorkflowFieldValueTypes.Text or WorkflowFieldValueTypes.User or WorkflowFieldValueTypes.Dept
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
        AllowedOperators = valueType == WorkflowFieldValueTypes.Text
            ? ["eq", "ne", "like", "notLike"]
            : ["eq", "ne", "gt", "ge", "lt", "le"],
        Conditionable = true,
        Permissionable = false,
        ServerOwned = true
    };

    private static bool CheckDescriptor(WorkflowFieldDescriptor descriptor, string reference,
        ValidationSession session)
    {
        if (descriptor.Conditionable)
        {
            return true;
        }
        session.Issues.Add(WorkflowValidationIssue.Error(
            descriptor.UnsupportedReason ?? $"字段 [{descriptor.Path}] 不支持条件",
            session.StepId, session.BranchId, reference));
        return false;
    }

    private static WorkflowValidationIssue UnknownField(string reference, ValidationSession session)
        => WorkflowValidationIssue.Error($"条件字段 [{reference}] 未在绑定表单或系统变量中声明",
            session.StepId, session.BranchId, reference);

    private static WorkflowValidationIssue UnsupportedOperator(WorkflowFieldDescriptor descriptor, string op,
        string reference, ValidationSession session)
        => WorkflowValidationIssue.Error(
            $"字段 [{descriptor.Path}] 不支持运算符 [{op}]，仅支持 {string.Join('/', descriptor.AllowedOperators)}",
            session.StepId, session.BranchId, reference);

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
                WorkflowFieldValueTypes.Text => value.Kind == WorkflowConditionValueKind.Text,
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
        WorkflowConditionValue expected, ValidationSession session)
    {
        if (descriptor.OptionSource is not { } source || op is not ("eq" or "ne" or "in" or "notIn"))
        {
            return;
        }
        var issues = session.Issues;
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
                    session.StepId, session.BranchId, descriptor.Path));
                return;
            }
            if (!session.Cache.TryGetValue(source.DictType, out allowed))
            {
                var dict = await dictionaries.GetAllDictAsync(source.DictType, session.CancellationToken);
                allowed = dict.Keys.ToHashSet(StringComparer.Ordinal);
                session.Cache[source.DictType] = allowed;
            }
        }
        else if (source.Kind == "remote")
        {
            if (string.IsNullOrWhiteSpace(source.SourceKey) || !_remoteSources.Any(remote => remote.IsRegistered(source.SourceKey)))
            {
                issues.Add(WorkflowValidationIssue.Error($"远程数据源 [{source.SourceKey}] 未在服务端登记",
                    session.StepId, session.BranchId, descriptor.Path));
            }
            return;
        }
        else
        {
            issues.Add(WorkflowValidationIssue.Error($"字段 [{descriptor.Path}] 的选项来源 [{source.Kind}] 不受支持",
                session.StepId, session.BranchId, descriptor.Path));
            return;
        }
        foreach (var value in values)
        {
            if (!allowed.Contains(value.ScalarText))
            {
                issues.Add(WorkflowValidationIssue.Error(
                        $"字段 [{descriptor.Path}] 的条件值 [{value.ScalarText}] 不在允许选项中",
                    session.StepId, session.BranchId, descriptor.Path));
            }
        }
    }
}
