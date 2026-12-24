using System.Text.Json;
using System.Text.RegularExpressions;

using MudAdmin.Api.Contracts.Workflow;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>在线 Schema 描述符构建；字段遍历只存在于规则器 Data 分块。</summary>
public static partial class WorkflowFormFieldDescriptorBuilder
{
    private static readonly string[] Equality = [WorkflowConditionOperators.Equal, WorkflowConditionOperators.NotEqual];
    private static readonly string[] Ordering =
    [
        WorkflowConditionOperators.Equal, WorkflowConditionOperators.NotEqual,
        WorkflowConditionOperators.Greater, WorkflowConditionOperators.GreaterOrEqual,
        WorkflowConditionOperators.Less, WorkflowConditionOperators.LessOrEqual
    ];
    private static readonly string[] Text = [.. Ordering, WorkflowConditionOperators.Like, WorkflowConditionOperators.NotLike];
    private static readonly string[] Membership = [WorkflowConditionOperators.In, WorkflowConditionOperators.NotIn];
    private static readonly string[] Range = [WorkflowConditionOperators.Between, WorkflowConditionOperators.NotBetween];
    private static readonly Regex FieldNamePattern = GetFieldNamePattern();
    private static readonly Regex RemoteSourceKeyPattern = GetRemoteSourceKeyPattern();

    /// <summary>从 form-create 包装 JSON 构建描述符；空内容返回空列表。</summary>
    public static IReadOnlyList<WorkflowFieldDescriptor> Build(string? json)
        => WorkflowFormRuleValidator.BuildFieldDescriptors(json);

    internal static WorkflowFieldDescriptor Create(JsonElement node, string path, bool insideSubForm)
    {
        var type = node.TryGetProperty("type", out var typeElement) ? typeElement.GetString() ?? "" : "";
        var field = node.TryGetProperty("field", out var fieldElement) ? fieldElement.GetString() ?? "" : "";
        var title = node.TryGetProperty("title", out var titleElement) && titleElement.ValueKind == JsonValueKind.String
            ? titleElement.GetString()
            : field;
        var props = node.TryGetProperty("props", out var propsElement) && propsElement.ValueKind == JsonValueKind.Object
            ? propsElement
            : (JsonElement?)null;
        var multiple = BoolProp(props, "multiple");
        var (valueType, shape, operators, conditionable, permissionable, serverOwned, reason) = Semantics(type, props, multiple);
        if (insideSubForm && conditionable)
        {
            conditionable = false;
            reason = "子表单行字段不支持跨行条件";
        }

        IReadOnlyList<WorkflowFieldOption>? options = null;
        WorkflowFieldOptionSource? source = null;
        if (type is "checkbox" or "radio" or "select" or "aTreeSelect")
        {
            var normalizedOptions = StaticOptions(node);
            if (normalizedOptions.Count > 0)
            {
                options = normalizedOptions;
                valueType = OptionValueType(normalizedOptions[0].Value) ?? valueType;
                source = new WorkflowFieldOptionSource("static");
            }
        }
        else if (type == "dictSelect")
        {
            var dictType = StringProp(props, "dictType")?.Trim();
            if (!string.IsNullOrWhiteSpace(dictType))
            {
                source = new WorkflowFieldOptionSource("dict", DictType: dictType);
            }
        }
        else if (type == "remoteSelect")
        {
            var sourceKey = StringProp(props, "sourceKey")?.Trim();
            if (!string.IsNullOrWhiteSpace(sourceKey) && RemoteSourceKeyPattern.IsMatch(sourceKey))
            {
                source = new WorkflowFieldOptionSource("remote", SourceKey: sourceKey);
            }
        }

        return new WorkflowFieldDescriptor
        {
            Field = field,
            Path = path,
            Title = string.IsNullOrWhiteSpace(title) ? field : title,
            ControlType = type,
            ValueType = valueType,
            ValueShape = shape,
            Multiple = type is "datePicker" or "timePicker" && shape == WorkflowFieldValueShapes.Range
                ? true
                : shape == WorkflowFieldValueShapes.MultiSelect
                    ? true
                    : null,
            Required = HasRequiredRule(node),
            Options = options,
            OptionSource = source,
            AllowedOperators = conditionable ? operators : [],
            Conditionable = conditionable,
            Permissionable = permissionable,
            ServerOwned = serverOwned,
            UnsupportedReason = conditionable ? null : reason
        };
    }

    private static (string ValueType, string Shape, string[] Operators, bool Conditionable,
        bool Permissionable, bool ServerOwned, string? Reason) Semantics(string type, JsonElement? props, bool multiple)
        => type switch
        {
            "input" or "textarea" => (WorkflowFieldValueTypes.Text, WorkflowFieldValueShapes.Scalar, Text, true, true, false, null),
            "inputNumber" or "rate" => (WorkflowFieldValueTypes.Number, WorkflowFieldValueShapes.Scalar, Ordering, true, true, false, null),
            "switch" => (WorkflowFieldValueTypes.Boolean, WorkflowFieldValueShapes.Scalar, Equality, true, true, false, null),
            "slider" when BoolProp(props, "range") => (WorkflowFieldValueTypes.Number, WorkflowFieldValueShapes.Range, Range, true, true, false, null),
            "slider" when multiple => (WorkflowFieldValueTypes.Number, WorkflowFieldValueShapes.MultiSelect, Membership, true, true, false, null),
            "slider" => (WorkflowFieldValueTypes.Number, WorkflowFieldValueShapes.Scalar, Ordering, true, true, false, null),
            "checkbox" => (WorkflowFieldValueTypes.Text, WorkflowFieldValueShapes.MultiSelect, Membership, true, true, false, null),
            "radio" or "select" or "aTreeSelect" => Choice(WorkflowFieldValueTypes.Text, multiple),
            "userSelect" => Choice(WorkflowFieldValueTypes.User, multiple),
            "deptSelect" => Choice(WorkflowFieldValueTypes.Dept, multiple),
            "dictSelect" => Choice(WorkflowFieldValueTypes.Text, multiple),
            "remoteSelect" => Choice(WorkflowFieldValueTypes.Dept, multiple),
            "cascader" => (WorkflowFieldValueTypes.Composite, WorkflowFieldValueShapes.Composite,
                [], false, true, false, "级联值包含路径数组，不支持字段条件"),
            "datePicker" or "timePicker" => DateSemantics(type, props, multiple),
            "billCode" => (WorkflowFieldValueTypes.Text, WorkflowFieldValueShapes.Scalar, [], false, false, true,
                "服务端托管字段不参与设计态条件与字段权限"),
            "subForm" or "group" => (WorkflowFieldValueTypes.Composite, WorkflowFieldValueShapes.Composite, [], false, false, false,
                "子表单容器不支持字段条件"),
            "upload" or "fcEditor" or "signaturePad" => (WorkflowFieldValueTypes.Composite, WorkflowFieldValueShapes.Composite,
                [], false, true, false, "附件、富文本与签名不支持字段条件"),
            _ => (WorkflowFieldValueTypes.Composite, WorkflowFieldValueShapes.Composite, [], false, false, false,
                "布局或未登记控件不支持字段条件")
        };

    private static (string, string, string[], bool, bool, bool, string?) Choice(string valueType, bool multiple)
        => multiple
            ? (valueType, WorkflowFieldValueShapes.MultiSelect, Membership, true, true, false, null)
            : (valueType, WorkflowFieldValueShapes.SingleSelect, Equality, true, true, false, null);

    private static (string, string, string[], bool, bool, bool, string?) DateSemantics(string type, JsonElement? props,
        bool multiple)
    {
        var pickerType = StringProp(props, "type")?.ToLowerInvariant() ?? "";
        var format = StringProp(props, "valueFormat") ?? "";
        var valueType = pickerType.Contains("datetime", StringComparison.Ordinal)
                        || format.Contains('H') || format.Contains('h') || format.Contains('s')
            ? WorkflowFieldValueTypes.DateTime
            : WorkflowFieldValueTypes.Date;
        if (pickerType.EndsWith("range", StringComparison.Ordinal) || BoolProp(props, "range") || multiple)
        {
            return (valueType, WorkflowFieldValueShapes.Range, Range, true, true, false, null);
        }
        return (valueType, WorkflowFieldValueShapes.Scalar, Ordering, true, true, false, null);
    }

    /// <summary>表单声明的必填（validate 数组中存在 required=true）</summary>
    private static bool HasRequiredRule(JsonElement node)
    {
        if (!node.TryGetProperty("validate", out var validate) || validate.ValueKind != JsonValueKind.Array)
        {
            return false;
        }
        foreach (var item in validate.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object
                && item.TryGetProperty("required", out var required)
                && required.ValueKind == JsonValueKind.True)
            {
                return true;
            }
        }
        return false;
    }

    private static List<WorkflowFieldOption> StaticOptions(JsonElement node)
    {
        if (!node.TryGetProperty("options", out var options) || options.ValueKind != JsonValueKind.Array)
        {
            return [];
        }
        var result = new List<WorkflowFieldOption>();
        foreach (var item in options.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("value", out var value))
            {
                continue;
            }
            object? optionValue = value.ValueKind switch
            {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Number when value.TryGetDecimal(out var number) => number,
                JsonValueKind.Number when value.TryGetDouble(out var number) && double.IsFinite(number) => number,
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => null
            };
            if (optionValue is null)
            {
                continue;
            }
            var label = item.TryGetProperty("label", out var labelElement) && labelElement.ValueKind == JsonValueKind.String
                ? labelElement.GetString()
                : null;
            var disabled = item.TryGetProperty("disabled", out var disabledElement) && disabledElement.ValueKind == JsonValueKind.True;
            result.Add(new WorkflowFieldOption(optionValue, label ?? OptionText(optionValue),
                disabled ? true : null));
        }
        return result;
    }

    private static string OptionText(object value) => value switch
    {
        bool flag => flag ? "true" : "false",
        _ => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty
    };

    private static string? OptionValueType(object? value) => value switch
    {
        string => WorkflowFieldValueTypes.Text,
        bool => WorkflowFieldValueTypes.Boolean,
        decimal or int or long or short or sbyte or byte or uint or ulong => WorkflowFieldValueTypes.Number,
        float number when float.IsFinite(number) => WorkflowFieldValueTypes.Number,
        double number when double.IsFinite(number) => WorkflowFieldValueTypes.Number,
        JsonElement element when element.ValueKind == JsonValueKind.String => WorkflowFieldValueTypes.Text,
        JsonElement element when element.ValueKind is JsonValueKind.True or JsonValueKind.False
            => WorkflowFieldValueTypes.Boolean,
        JsonElement element when element.ValueKind == JsonValueKind.Number && element.TryGetDecimal(out _)
            => WorkflowFieldValueTypes.Number,
        JsonElement element when element.ValueKind == JsonValueKind.Number
            && element.TryGetDouble(out var number) && double.IsFinite(number)
            => WorkflowFieldValueTypes.Number,
        _ => null
    };

    /// <summary>校验描述符不变量；静态选项必须同质且与字段值类型一致。</summary>
    internal static string? ValidateDescriptor(WorkflowFieldDescriptor descriptor)
    {
        if (!IsValidFieldName(descriptor.Field))
        {
            return "字段名非法";
        }
        var pathSegments = descriptor.Path?.Split('.');
        if (pathSegments is not { Length: > 0 }
            || pathSegments.Any(segment => !IsValidFieldName(segment))
            || pathSegments[^1] != descriptor.Field)
        {
            return "字段路径非法或末段与字段名不一致";
        }
        if (string.IsNullOrWhiteSpace(descriptor.Title))
        {
            return "字段标题不能为空";
        }
        if (string.IsNullOrEmpty(descriptor.ControlType))
        {
            return "字段控件类型不能为空";
        }
        if (descriptor.ValueType is not (WorkflowFieldValueTypes.Text or WorkflowFieldValueTypes.Number
                or WorkflowFieldValueTypes.Boolean or WorkflowFieldValueTypes.Date or WorkflowFieldValueTypes.DateTime
                or WorkflowFieldValueTypes.User or WorkflowFieldValueTypes.Dept or WorkflowFieldValueTypes.Array
                or WorkflowFieldValueTypes.Composite))
        {
            return "字段值类型非法";
        }
        if (descriptor.ValueShape is not (WorkflowFieldValueShapes.Scalar or WorkflowFieldValueShapes.SingleSelect
                or WorkflowFieldValueShapes.MultiSelect or WorkflowFieldValueShapes.Range
                or WorkflowFieldValueShapes.Composite))
        {
            return "字段值形状非法";
        }
        if (descriptor.AllowedOperators is null
            || descriptor.AllowedOperators.Any(operatorName => !WorkflowConditionOperators.All.Contains(operatorName)))
        {
            return "字段包含不支持的运算符";
        }
        if (descriptor.ServerOwned && (descriptor.Conditionable || descriptor.Permissionable))
        {
            return "服务端托管字段不能配置条件或权限";
        }
        if (descriptor.Conditionable && descriptor.AllowedOperators.Count == 0)
        {
            return "可条件字段至少需要一个运算符";
        }
        if (!descriptor.Conditionable && descriptor.AllowedOperators.Count > 0)
        {
            return "不可条件字段不能声明运算符";
        }

        if (descriptor.Options is { } options)
        {
            if (options.Any(option => option is null || option.Label is null || OptionValueType(option.Value) is null))
            {
                return "静态选项格式非法";
            }
            if (descriptor.OptionSource?.Kind == "static")
            {
                var valueTypes = options.Select(option => OptionValueType(option.Value))
                    .ToHashSet(StringComparer.Ordinal);
                if (valueTypes.Count > 1)
                {
                    return "静态选项值类型必须一致";
                }
                if (valueTypes.Count == 1 && !valueTypes.Contains(descriptor.ValueType))
                {
                    return "静态选项值与字段值类型不一致";
                }
            }
        }

        var source = descriptor.OptionSource;
        if (source is null)
        {
            return descriptor.Options is null ? null : "静态选项缺少选项来源";
        }
        return source.Kind switch
        {
            "static" => descriptor.Options is null ? "静态选项来源缺少 options" : null,
            "dict" => string.IsNullOrWhiteSpace(source.DictType)
                ? "字典选项缺少字典类型"
                : descriptor.Options is null ? null : "字典选项不得复制静态选项",
            "remote" when !string.IsNullOrWhiteSpace(source.SourceKey)
                && RemoteSourceKeyPattern.IsMatch(source.SourceKey)
                => descriptor.Options is null ? null : "远程选项不得复制静态选项",
            "remote" => "远程选项来源非法",
            _ => "选项来源格式非法"
        };
    }

    private static bool IsValidFieldName(string? value)
        => value is not null && FieldNamePattern.IsMatch(value)
            && value is not "__proto__" and not "constructor" and not "prototype";

    private static bool BoolProp(JsonElement? props, string name)
        => props is { } element && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static string? StringProp(JsonElement? props, string name)
        => props is { } element && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.Compiled)]
    private static partial Regex GetFieldNamePattern();
    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_-]{0,63}$", RegexOptions.Compiled)]
    private static partial Regex GetRemoteSourceKeyPattern();
}
