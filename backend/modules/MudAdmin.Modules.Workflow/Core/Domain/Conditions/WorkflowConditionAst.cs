using System.Text.Json;

using MudAdmin.Api.Contracts.Workflow;

namespace MudAdmin.Modules.Workflow.Domain.Conditions;

/// <summary>condition-v1 可视化条件 AST；只负责语法、限制与类型化求值。</summary>
[NonPersistentDomainType]
public abstract record WorkflowConditionAst
{
    public const string Prefix = "condition-v1";
    public const int MaxDepth = 5;
    public const int MaxNodes = 100;
    public const int MaxGroupChildren = 20;
    public const int MaxSerializedLength = 3800;

    public static bool IsEnvelope(string? condition)
        => condition is not null && condition.TrimStart().StartsWith(Prefix + "@@", StringComparison.Ordinal);

    public static WorkflowConditionAst Parse(string? condition)
    {
        if (!IsEnvelope(condition))
        {
            throw new DomainException("条件不是 condition-v1 AST 信封");
        }
        var text = condition!.Trim();
        if (text.Length > MaxSerializedLength)
        {
            throw new DomainException($"条件 AST 序列化后不能超过 {MaxSerializedLength} 个字符");
        }
        var body = text[(Prefix.Length + 2)..];
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(body, new JsonDocumentOptions
            {
                // JSON 容器深度约为 AST 逻辑深度的两倍；解析后仍按 AST 深度严格收口。
                MaxDepth = MaxDepth * 2 + 2,
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow
            });
        }
        catch (JsonException ex)
        {
            throw new DomainException($"条件 AST 不是合法 JSON：{ex.Message}");
        }
        using (document)
        {
            var count = 0;
            return ParseNode(document.RootElement, 1, ref count);
        }
    }

    public static void Validate(string? condition)
        => Parse(condition);

    public string Serialize()
    {
        EnsureLimits(this);
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            WriteNode(writer, this);
        }
        var text = Prefix + "@@" + System.Text.Encoding.UTF8.GetString(stream.ToArray());
        if (text.Length > MaxSerializedLength)
        {
            throw new DomainException($"条件 AST 序列化后不能超过 {MaxSerializedLength} 个字符");
        }
        // 公开记录可直接构造，序列化前复用解析门禁，避免绕过深度/节点/形状限制。
        Parse(text);
        return text;
    }

    public abstract bool Evaluate(IReadOnlyDictionary<string, object?>? variables);

    internal static void EnsureLimits(WorkflowConditionAst ast)
    {
        var count = 0;
        VisitLimits(ast, 1, ref count);
    }

    private static void VisitLimits(WorkflowConditionAst node, int depth, ref int count)
    {
        if (depth > MaxDepth)
        {
            throw new DomainException($"条件 AST 嵌套深度不能超过 {MaxDepth} 层");
        }
        if (++count > MaxNodes)
        {
            throw new DomainException($"条件 AST 节点总数不能超过 {MaxNodes} 个");
        }
        if (node is WorkflowConditionGroup group)
        {
            if (group.GroupOperator is not ("all" or "any") || group.Children.Count is 0 or > MaxGroupChildren)
            {
                throw new DomainException($"条件 AST 每组必须包含 1~{MaxGroupChildren} 个子项");
            }
            foreach (var child in group.Children)
            {
                VisitLimits(child, depth + 1, ref count);
            }
        }
    }

    private static WorkflowConditionAst ParseNode(JsonElement element, int depth, ref int count)
    {
        if (depth > MaxDepth)
        {
            throw new DomainException($"条件 AST 嵌套深度不能超过 {MaxDepth} 层");
        }
        if (++count > MaxNodes)
        {
            throw new DomainException($"条件 AST 节点总数不能超过 {MaxNodes} 个");
        }
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new DomainException("条件 AST 节点必须是 JSON 对象");
        }
        if (!element.TryGetProperty("op", out var opElement) || opElement.ValueKind != JsonValueKind.String)
        {
            throw new DomainException("条件 AST 节点缺少 op");
        }
        var op = opElement.GetString();
        if (op == "compare")
        {
            EnsureKeys(element, "op", "field", "operator", "value");
            var field = RequiredString(element, "field");
            var formDataPath = WorkflowConditionPath.TryParseFormData(field, out _);
            var systemVariable = WorkflowConditionPath.TryParse(field, out var location)
                                 && location.Segments.Count == 0
                                 && field is WorkflowConstants.BusinessId or WorkflowConstants.Initiator
                                     or WorkflowConstants.InitiatorDeptId;
            if (!string.Equals(field, field.Trim(), StringComparison.Ordinal)
                || !formDataPath && !systemVariable)
            {
                throw new DomainException($"条件字段必须使用 formData.* 路径或系统变量名，实际为 [{field}]");
            }
            var conditionOperator = RequiredString(element, "operator");
            if (!WorkflowConditionOperators.All.Contains(conditionOperator))
            {
                throw new DomainException($"条件 AST 不支持运算符 [{conditionOperator}]");
            }
            if (!element.TryGetProperty("value", out var value))
            {
                throw new DomainException("条件 AST 比较节点缺少 value");
            }
            ValidateValue(value);
            if (conditionOperator is "between" or "notBetween"
                && (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != 2))
            {
                throw new DomainException("between/notBetween 必须提供恰好两个值");
            }
            if (conditionOperator is "in" or "notIn"
                && (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() == 0))
            {
                throw new DomainException("in/notIn 的值必须是非空标量数组");
            }
            if (conditionOperator is not ("in" or "notIn" or "between" or "notBetween")
                && value.ValueKind == JsonValueKind.Array)
            {
                throw new DomainException("标量比较运算符的值不能是数组");
            }
            return new WorkflowConditionCompare(field, conditionOperator, value.Clone());
        }
        if (op == "all" || op == "any")
        {
            EnsureKeys(element, "op", "children");
            if (!element.TryGetProperty("children", out var children) || children.ValueKind != JsonValueKind.Array)
            {
                throw new DomainException("条件 AST 条件组 children 必须是数组");
            }
            if (children.GetArrayLength() is 0 or > MaxGroupChildren)
            {
                throw new DomainException($"条件 AST 每组必须包含 1~{MaxGroupChildren} 个子项");
            }
            var items = new List<WorkflowConditionAst>(children.GetArrayLength());
            foreach (var child in children.EnumerateArray())
            {
                items.Add(ParseNode(child, depth + 1, ref count));
            }
            return new WorkflowConditionGroup(op, items);
        }
        throw new DomainException($"条件 AST 不支持 op [{op}]，仅支持 compare/all/any");
    }

    private static void ValidateValue(JsonElement value)
    {
        if (value.ValueKind is JsonValueKind.String or JsonValueKind.True or JsonValueKind.False)
        {
            return;
        }
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out _))
        {
            return;
        }
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                if (item.ValueKind is JsonValueKind.Array or JsonValueKind.Object or JsonValueKind.Null
                    || item.ValueKind == JsonValueKind.Number && !item.TryGetDecimal(out _))
                {
                    throw new DomainException("条件 AST value 仅允许 JSON 标量或标量数组");
                }
            }
            return;
        }
        throw new DomainException("条件 AST value 仅允许 JSON 标量或标量数组");
    }

    private static string RequiredString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(value.GetString()))
        {
            throw new DomainException($"条件 AST {name} 必须是非空字符串");
        }
        return value.GetString()!;
    }

    private static void EnsureKeys(JsonElement element, params string[] allowed)
    {
        var keys = allowed.ToHashSet(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!keys.Contains(property.Name))
            {
                throw new DomainException($"条件 AST 节点包含未允许字段 [{property.Name}]");
            }
        }
    }

    private static void WriteNode(Utf8JsonWriter writer, WorkflowConditionAst node)
    {
        switch (node)
        {
            case WorkflowConditionCompare compare:
                writer.WriteStartObject();
                writer.WriteString("op", "compare");
                writer.WriteString("field", compare.Field);
                writer.WriteString("operator", compare.Operator);
                writer.WritePropertyName("value");
                compare.Value.WriteTo(writer);
                writer.WriteEndObject();
                return;
            case WorkflowConditionGroup group:
                writer.WriteStartObject();
                writer.WriteString("op", group.GroupOperator);
                writer.WritePropertyName("children");
                writer.WriteStartArray();
                foreach (var child in group.Children)
                {
                    WriteNode(writer, child);
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
                return;
            default:
                throw new DomainException("未知条件 AST 节点类型");
        }
    }
}

/// <summary>字段比较节点。</summary>
public sealed record WorkflowConditionCompare(string Field, string Operator, JsonElement Value)
    : WorkflowConditionAst
{
    public override bool Evaluate(IReadOnlyDictionary<string, object?>? variables)
    {
        var path = WorkflowConditionPath.Parse(Field);
        if (!path.TryResolve(variables, out var raw))
        {
            return false;
        }
        return WorkflowConditionValue.FromObject(raw).Compare(Operator, WorkflowConditionValue.FromJson(Value));
    }
}

/// <summary>all/any 条件组，求值时短路。</summary>
public sealed record WorkflowConditionGroup(string GroupOperator, IReadOnlyList<WorkflowConditionAst> Children)
    : WorkflowConditionAst
{
    public override bool Evaluate(IReadOnlyDictionary<string, object?>? variables)
    {
        EnsureLimits(this);
        return GroupOperator == "all"
            ? Children.All(child => child.Evaluate(variables))
            : Children.Any(child => child.Evaluate(variables));
    }
}
