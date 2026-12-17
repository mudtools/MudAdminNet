using System.Text.Json;

using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Forms.Validation;

/// <summary>
/// 表单结构校验（节点遍历部分）：控件类型白名单、层级语义、单据编号与远程数据源约束、禁用键检查。
/// 与 <see cref="WorkflowFormSchemaValidator"/> 同为 partial，按文件计行数门禁。
/// </summary>
public static partial class WorkflowFormSchemaValidator
{
    /// <summary>
    /// 一次节点遍历的上下文快照：层级语义与校验开关集中传递，避免调用点散传多个布尔量。
    /// 不可变（record），子层级用 <c>with</c> 派生新快照。
    /// </summary>
    private sealed record ValidationProfile(bool AllowPrimitives, bool AllowCalculate, bool InsideSubForm,
        bool ValidateControlTargets);

    /// <summary>根规则：允许展示型纯文本、允许公式、非子表单、校验联动目标。</summary>
    private static readonly ValidationProfile RootProfile =
        new(true, true, false, true);

    /// <summary>子表单 props.rule：只允许控件对象、禁止公式、子表单语义、仍需校验联动目标。</summary>
    private static readonly ValidationProfile SubFormProfile =
        new(false, false, true, true);

    private static void ValidateNodes(JsonElement nodes, int depth, ref int count, HashSet<string> fields,
        HashSet<string> remoteSources, ValidationProfile profile)
    {
        if (profile.ValidateControlTargets)
        {
            ValidateControlTargets(nodes);
        }
        if (depth > WorkflowFormRuleValidator.MaxDepth)
        {
            throw new DomainException($"表单嵌套层级超过 {WorkflowFormRuleValidator.MaxDepth} 层限制");
        }
        foreach (var node in nodes.EnumerateArray())
        {
            // 展示型控件（aDivider 等）的 children 允许纯文本；子表单子规则只能是控件节点
            if (node.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True
                or JsonValueKind.False)
            {
                if (!profile.AllowPrimitives)
                {
                    throw new DomainException("子表单子规则必须是 JSON 对象");
                }
                continue;
            }
            if (++count > WorkflowFormRuleValidator.MaxNodes)
            {
                throw new DomainException($"表单控件数量超过 {WorkflowFormRuleValidator.MaxNodes} 个限制");
            }
            if (node.ValueKind != JsonValueKind.Object)
            {
                throw new DomainException("表单控件节点必须是 JSON 对象");
            }

            ValidateKeys(node);

            if (!node.TryGetProperty("type", out var typeElement) || typeElement.ValueKind != JsonValueKind.String)
            {
                throw new DomainException("表单控件缺少 type");
            }
            var type = typeElement.GetString()!;
            if (!AllowedTypes.Contains(type))
            {
                throw new DomainException($"字段 {FieldOf(node)} 不允许使用 {type} 类型");
            }
            string? field = null;

            var isSubForm = SubFormTypes.Contains(type);
            if (isSubForm && node.TryGetProperty("children", out _))
            {
                throw new DomainException($"字段 {FieldOf(node)} 的子规则必须放在 props.rule");
            }
            if (string.Equals(type, "billCode", StringComparison.Ordinal))
            {
                ValidateBillCode(node, profile.InsideSubForm);
            }
            if (string.Equals(type, "upload", StringComparison.Ordinal))
            {
                if (node.TryGetProperty("children", out _))
                {
                    throw new DomainException($"字段 {FieldOf(node)} 是附件控件，不能包含子节点");
                }
                if (node.TryGetProperty("props", out var uploadProps) && uploadProps.ValueKind == JsonValueKind.Object)
                {
                    foreach (var property in uploadProps.EnumerateObject())
                    {
                        if (!UploadPropKeys.Contains(property.Name))
                        {
                            throw new DomainException($"字段 {FieldOf(node)} 的附件属性 {property.Name} 不允许");
                        }
                    }
                }
            }
            if (string.Equals(type, "remoteSelect", StringComparison.Ordinal))
            {
                ValidateRemoteSelect(node, FieldOf(node), remoteSources);
            }

            JsonElement? subRules = null;
            if (node.TryGetProperty("props", out var propsElement) && propsElement.ValueKind == JsonValueKind.Object
                && propsElement.TryGetProperty("rule", out var ruleElement))
            {
                if (!isSubForm)
                {
                    throw new DomainException($"字段 {FieldOf(node)} 不允许在 props 中定义 rule");
                }
                if (ruleElement.ValueKind != JsonValueKind.Array)
                {
                    throw new DomainException($"字段 {FieldOf(node)} 的 props.rule 必须是数组");
                }
                subRules = ruleElement;
            }

            if (node.TryGetProperty("field", out var fieldElement))
            {
                if (fieldElement.ValueKind != JsonValueKind.String)
                {
                    throw new DomainException($"字段 {FieldOf(node)} 的 field 必须是字符串");
                }
                field = fieldElement.GetString()!;
                if (!FieldPattern.IsMatch(field))
                {
                    throw new DomainException($"字段 {field} 名称非法：仅允许字母/数字/下划线，且以字母或下划线开头");
                }
                if (!fields.Add(field))
                {
                    throw new DomainException($"字段 {field} 在同一层级重复");
                }
            }

            if (node.TryGetProperty("calculate", out var calculateElement))
            {
                if (!profile.AllowCalculate)
                {
                    throw new DomainException($"字段 {FieldOf(node)} 所在子表单不支持公式计算");
                }
                if (field is null)
                {
                    throw new DomainException("公式只能配置在绑定字段的控件上");
                }
                if (WorkflowFormCalculationEngine.NonCalculableTypes.Contains(type))
                {
                    throw new DomainException($"字段 {field} 的类型 {type} 不支持公式计算");
                }
                WorkflowFormCalculationEngine.ValidateCalculate(calculateElement, field);
            }

            if (node.TryGetProperty("control", out var controlElement))
            {
                WorkflowFormControlRules.ValidateControl(controlElement, FieldOf(node));
            }

            if (node.TryGetProperty("validate", out var validateElement))
            {
                WorkflowFormValueRules.ValidateValidation(validateElement, FieldOf(node));
            }

            if (node.TryGetProperty("children", out var children))
            {
                if (children.ValueKind == JsonValueKind.String)
                {
                    continue; // 动态子表单以字符串引用，交给运行时渲染器处理
                }
                if (children.ValueKind != JsonValueKind.Array)
                {
                    throw new DomainException($"字段 {FieldOf(node)} 的 children 必须是数组");
                }
                // 布局 children 仍属同一数据层：共享字段集合，避免同名字段绕过重复校验
                ValidateNodes(children, depth + 1, ref count, fields,
                    remoteSources, profile with { ValidateControlTargets = false });
            }

            if (subRules is { } rules)
            {
                ValidateNodes(rules, depth + 1, ref count, new HashSet<string>(StringComparer.Ordinal),
                    remoteSources, SubFormProfile);
            }
        }
    }

    /// <summary>
    /// 单据编号控件：值由服务端取号覆盖，客户端值无效。
    /// 草稿允许 ruleCode 为空（便于先摆控件），发布时由 <see cref="WorkflowFormFieldAccessor.ExtractBillCodeFields"/> 校验可用性；
    /// 禁止子节点与子表单内使用（子表单按行取号语义不成立）。
    /// </summary>
    private static void ValidateBillCode(JsonElement node, bool insideSubForm)
    {
        var label = FieldOf(node);
        if (insideSubForm)
        {
            throw new DomainException($"字段 {label} 是单据编号控件，不能放在子表单或分组内");
        }
        if (node.TryGetProperty("children", out _))
        {
            throw new DomainException($"字段 {label} 是单据编号控件，不能包含子节点");
        }
        if (!node.TryGetProperty("field", out var field) || field.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(field.GetString()))
        {
            throw new DomainException($"单据编号控件 {label} 必须声明 field");
        }
        if (!node.TryGetProperty("props", out var props))
        {
            return;
        }
        if (props.ValueKind != JsonValueKind.Object)
        {
            throw new DomainException($"字段 {label} 的 props 必须是对象");
        }
        foreach (var property in props.EnumerateObject())
        {
            if (!BillCodePropKeys.Contains(property.Name))
            {
                throw new DomainException($"字段 {label} 的单据编号属性 {property.Name} 不允许");
            }
            switch (property.Name)
            {
                case "ruleCode":
                    if (property.Value.ValueKind != JsonValueKind.String)
                    {
                        throw new DomainException($"字段 {label} 的规则编码必须是字符串");
                    }
                    var ruleCode = property.Value.GetString() ?? string.Empty;
                    if (ruleCode.Length > 0 && !BillRuleCodePattern.IsMatch(ruleCode))
                    {
                        throw new DomainException(
                            $"字段 {label} 的规则编码非法：仅允许字母/数字/下划线，以字母开头，长度 3~64");
                    }
                    break;
                case "placeholder":
                    if (property.Value.ValueKind != JsonValueKind.String
                        || property.Value.GetString()!.Length > 100)
                    {
                        throw new DomainException($"字段 {label} 的占位提示必须是 100 字以内的字符串");
                    }
                    break;
                case "disabled":
                    if (property.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                    {
                        throw new DomainException($"字段 {label} 的 disabled 必须是布尔值");
                    }
                    break;
            }
        }
    }

    private static void ValidateKeys(JsonElement node)
    {
        foreach (var property in node.EnumerateObject())
        {
            if (IsForbidden(property.Name))
            {
                throw new DomainException($"字段 {FieldOf(node)} 不允许使用 {property.Name} 属性");
            }
            if (property.Name == "props")
            {
                // 控件属性允许任意业务键（placeholder/disabled/options 等），只做禁用键扫描
                ValidateForbiddenDeep(property.Value);
                continue;
            }
            if (property.Name == "validate" || property.Name == "control" || property.Name == "info"
                || property.Name == "calculate")
            {
                continue; // 声明式配置，内部不承载 DOM/脚本属性
            }
            if (!AllowedKeys.Contains(property.Name))
            {
                throw new DomainException($"字段 {FieldOf(node)} 包含未允许的键 {property.Name}");
            }
        }
    }

    /// <summary>
    /// 联动目标必须存在于同一数据层，且不能指向控制字段自身。
    /// 布局 children 展开后仍属同层；group/subForm 的 props.rule 形成独立层级，不在此集合内。
    /// </summary>
    private static void ValidateControlTargets(JsonElement nodes)
    {
        var fields = new HashSet<string>(StringComparer.Ordinal);
        CollectLevelFields(nodes, fields);
        foreach (var node in EnumerateLevelNodes(nodes))
        {
            if (!node.TryGetProperty("control", out var control) || control.ValueKind != JsonValueKind.Array)
            {
                continue;
            }
            var source = node.TryGetProperty("field", out var sourceElement)
                         && sourceElement.ValueKind == JsonValueKind.String
                ? sourceElement.GetString()
                : null;
            foreach (var entry in control.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object
                    || !entry.TryGetProperty("rule", out var targets)
                    || targets.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }
                foreach (var target in targets.EnumerateArray())
                {
                    if (target.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }
                    var field = target.GetString()!;
                    if (!fields.Contains(field))
                    {
                        throw new DomainException($"字段 {source ?? FieldOf(node)} 的 control 目标 {field} 不在同一层级");
                    }
                    if (string.Equals(source, field, StringComparison.Ordinal))
                    {
                        throw new DomainException($"字段 {field} 的 control 目标不能引用自身");
                    }
                }
            }
        }
    }

    private static void CollectLevelFields(JsonElement nodes, HashSet<string> fields)
    {
        foreach (var node in EnumerateLevelNodes(nodes))
        {
            if (node.TryGetProperty("field", out var field) && field.ValueKind == JsonValueKind.String)
            {
                fields.Add(field.GetString()!);
            }
        }
    }

    private static IEnumerable<JsonElement> EnumerateLevelNodes(JsonElement nodes)
    {
        foreach (var node in nodes.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            yield return node;
            if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
            {
                foreach (var child in EnumerateLevelNodes(children))
                {
                    yield return child;
                }
            }
        }
    }

    /// <summary>远程选择控件：只认后台登记的 sourceKey，属性白名单固定，不接受 URL/请求头/脚本</summary>
    private static void ValidateRemoteSelect(JsonElement node, string field, HashSet<string> remoteSources)
    {
        if (!node.TryGetProperty("props", out var props) || props.ValueKind != JsonValueKind.Object)
        {
            throw new DomainException($"字段 {field} 的远程选择控件必须配置 props.sourceKey");
        }

        string? sourceKey = null;
        foreach (var property in props.EnumerateObject())
        {
            if (!RemoteSelectPropKeys.Contains(property.Name))
            {
                throw new DomainException($"字段 {field} 的远程选择属性 {property.Name} 不允许");
            }
            if (string.Equals(property.Name, "sourceKey", StringComparison.Ordinal))
            {
                if (property.Value.ValueKind != JsonValueKind.String)
                {
                    throw new DomainException($"字段 {field} 的远程数据源 sourceKey 必须是字符串");
                }
                sourceKey = property.Value.GetString();
            }
        }
        if (string.IsNullOrEmpty(sourceKey) || !RemoteSourceKeyPattern.IsMatch(sourceKey))
        {
            throw new DomainException($"字段 {field} 的远程数据源 sourceKey 非法：只允许字母开头、字母/数字/下划线/短横线");
        }
        remoteSources.Add(sourceKey);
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

    internal static string FieldOf(JsonElement node)
        => node.TryGetProperty("field", out var field) && field.ValueKind == JsonValueKind.String
            ? field.GetString()!
            : node.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String
                ? type.GetString()!
                : "unknown";

    private static bool TryGetInt(JsonElement element, string name, out int value)
    {
        value = 0;
        return element.TryGetProperty(name, out var property)
               && property.ValueKind == JsonValueKind.Number
               && property.TryGetInt32(out value);
    }
}
