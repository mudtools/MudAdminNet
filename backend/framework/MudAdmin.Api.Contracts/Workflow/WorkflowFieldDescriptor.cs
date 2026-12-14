namespace MudAdmin.Api.Contracts.Workflow;

/// <summary>统一工作流字段描述符版本。</summary>
public static class WorkflowFieldDescriptorContract
{
    public const int Version = 1;
}

/// <summary>字段值语义；人员/部门保存标识，日期保存 ISO 字符串。</summary>
public static class WorkflowFieldValueTypes
{
    public const string Text = "string";
    public const string Number = "number";
    public const string Boolean = "boolean";
    public const string Date = "date";
    public const string DateTime = "datetime";
    public const string User = "user";
    public const string Dept = "dept";
    public const string Array = "array";
    public const string Composite = "object";
}

/// <summary>字段值形状。</summary>
public static class WorkflowFieldValueShapes
{
    public const string Scalar = "scalar";
    public const string SingleSelect = "singleSelect";
    public const string MultiSelect = "multiSelect";
    public const string Range = "range";
    public const string Composite = "object";
}

/// <summary>可视化条件支持的运算符。</summary>
public static class WorkflowConditionOperators
{
    public const string Equal = "eq";
    public const string NotEqual = "ne";
    public const string Greater = "gt";
    public const string GreaterOrEqual = "ge";
    public const string Less = "lt";
    public const string LessOrEqual = "le";
    public const string Like = "like";
    public const string NotLike = "notLike";
    public const string In = "in";
    public const string NotIn = "notIn";
    public const string Between = "between";
    public const string NotBetween = "notBetween";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        Equal, NotEqual, Greater, GreaterOrEqual, Less, LessOrEqual,
        Like, NotLike, In, NotIn, Between, NotBetween
    };
}

/// <summary>静态选项；动态选项只暴露来源，不复制字典或远程数据。</summary>
public sealed record WorkflowFieldOption(object Value, string Label, bool? Disabled = null);

/// <summary>字段选项来源。</summary>
public sealed record WorkflowFieldOptionSource(string Kind, string? DictType = null, string? SourceKey = null);

/// <summary>
/// 条件编辑、字段权限、规则赋值和办理人解析共用的字段元数据。
/// 由宿主 JSON 管线输出 camelCase；path 为表单内路径，条件引用统一加 formData. 前缀。
/// </summary>
public sealed record WorkflowFieldDescriptor
{
    public required string Field { get; init; }
    public required string Path { get; init; }
    public required string Title { get; init; }
    public required string ControlType { get; init; }
    public required string ValueType { get; init; }
    public required string ValueShape { get; init; }
    public bool? Multiple { get; init; }

    /// <summary>表单自身声明的必填（validate.required）；节点字段权限追加的必填由权限配置单独表达</summary>
    public bool? Required { get; init; }
    public IReadOnlyList<WorkflowFieldOption>? Options { get; init; }
    public WorkflowFieldOptionSource? OptionSource { get; init; }
    public required IReadOnlyList<string> AllowedOperators { get; init; }
    public required bool Conditionable { get; init; }
    public required bool Permissionable { get; init; }
    public required bool ServerOwned { get; init; }
    public string? UnsupportedReason { get; init; }
}

/// <summary>与现有设计器问题模型同构的结构化校验问题。</summary>
public sealed record WorkflowValidationIssue(string Level, string Message, string? StepId = null,
    string? BranchId = null, string? Field = null)
{
    public static WorkflowValidationIssue Error(string message, string? stepId = null,
        string? branchId = null, string? field = null)
        => new("error", message, stepId, branchId, field);
}
