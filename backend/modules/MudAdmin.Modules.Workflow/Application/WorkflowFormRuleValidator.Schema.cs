using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

// 规则器分块：rule JSON 结构与白名单校验（节点/控制/校验/计算/远程源）。
public static partial class WorkflowFormRuleValidator
{
    private static void ValidateNodes(JsonElement nodes, int depth, ref int count, HashSet<string> fields,
        HashSet<string> remoteSources, bool allowPrimitives = true, bool allowCalculate = true,
        bool insideSubForm = false, bool validateControlTargets = true)
    {
        if (validateControlTargets)
        {
            ValidateControlTargets(nodes);
        }
        if (depth > MaxDepth)
        {
            throw new DomainException($"表单嵌套层级超过 {MaxDepth} 层限制");
        }
        foreach (var node in nodes.EnumerateArray())
        {
            // 展示型控件（aDivider 等）的 children 允许纯文本；子表单子规则只能是控件节点
            if (node.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True
                or JsonValueKind.False)
            {
                if (!allowPrimitives)
                {
                    throw new DomainException("子表单子规则必须是 JSON 对象");
                }
                continue;
            }
            if (++count > MaxNodes)
            {
                throw new DomainException($"表单控件数量超过 {MaxNodes} 个限制");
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
                ValidateBillCode(node, insideSubForm);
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
                if (!allowCalculate)
                {
                    throw new DomainException($"字段 {FieldOf(node)} 所在子表单不支持公式计算");
                }
                if (field is null)
                {
                    throw new DomainException("公式只能配置在绑定字段的控件上");
                }
                if (NonCalculableTypes.Contains(type))
                {
                    throw new DomainException($"字段 {field} 的类型 {type} 不支持公式计算");
                }
                ValidateCalculate(calculateElement, field);
            }

            if (node.TryGetProperty("control", out var controlElement))
            {
                ValidateControl(controlElement, FieldOf(node));
            }

            if (node.TryGetProperty("validate", out var validateElement))
            {
                ValidateValidation(validateElement, FieldOf(node));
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
                    remoteSources, allowPrimitives, allowCalculate, insideSubForm,
                    validateControlTargets: false);
            }

            if (subRules is { } rules)
            {
                ValidateNodes(rules, depth + 1, ref count, new HashSet<string>(StringComparer.Ordinal),
                    remoteSources, allowPrimitives: false, allowCalculate: false, insideSubForm: true);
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

    /// <summary>
    /// 单据编号控件：值由服务端取号覆盖，客户端值无效。
    /// 草稿允许 ruleCode 为空（便于先摆控件），发布时由 <see cref="ExtractBillCodeFields"/> 校验可用性；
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

    /// <summary>
    /// 声明式联动形状校验：条目键、目标字段、method/condition 词表；
    /// handle/prepend/child 等运行期回调与未登记词表一律拒绝（只认可静态求值的声明）。
    /// </summary>
    private static void ValidateControl(JsonElement control, string label)
    {
        if (control.ValueKind != JsonValueKind.Array)
        {
            throw new DomainException($"字段 {label} 的 control 必须是数组");
        }
        foreach (var entry in control.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                throw new DomainException($"字段 {label} 的 control 条目必须是对象");
            }
            foreach (var property in entry.EnumerateObject())
            {
                if (!ControlKeys.Contains(property.Name))
                {
                    throw new DomainException($"字段 {label} 的 control 条目包含未允许的键 {property.Name}");
                }
            }
            if (!entry.TryGetProperty("rule", out var targets) || targets.ValueKind != JsonValueKind.Array
                || targets.GetArrayLength() == 0)
            {
                throw new DomainException($"字段 {label} 的 control 条目 rule 必须是非空字段数组");
            }
            foreach (var target in targets.EnumerateArray())
            {
                if (target.ValueKind != JsonValueKind.String || !FieldPattern.IsMatch(target.GetString()!))
                {
                    throw new DomainException($"字段 {label} 的 control 目标字段名非法");
                }
            }
            if (entry.TryGetProperty("method", out var method)
                && (method.ValueKind != JsonValueKind.String || !ControlMethods.Contains(method.GetString()!)))
            {
                throw new DomainException($"字段 {label} 的 control method 不支持：{method}");
            }
            if (entry.TryGetProperty("condition", out var condition)
                && (condition.ValueKind != JsonValueKind.String
                    || !ControlConditions.Contains(condition.GetString()!)))
            {
                throw new DomainException($"字段 {label} 的 control condition 不支持：{condition}");
            }
        }
    }

    /// <summary>
    /// 字段校验规则形状白名单：条目键、required/pattern/min/max 的类型与范围。
    /// 设计器 mode 写法同样接受（前端保存前归一化为对应键，JSON 直填不强制）；
    /// email/validator 等未登记 mode 一律拒绝，避免运行期与服务端口径分叉。
    /// </summary>
    private static void ValidateValidation(JsonElement validate, string label)
    {
        if (validate.ValueKind != JsonValueKind.Array)
        {
            throw new DomainException($"字段 {label} 的 validate 必须是数组");
        }

        foreach (var entry in validate.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                throw new DomainException($"字段 {label} 的校验规则条目必须是对象");
            }
            foreach (var property in entry.EnumerateObject())
            {
                if (!ValidationKeys.Contains(property.Name))
                {
                    throw new DomainException($"字段 {label} 的校验规则条目包含未允许的键 {property.Name}");
                }
            }
            if (!entry.TryGetProperty("required", out _) && !entry.TryGetProperty("pattern", out _)
                && !entry.TryGetProperty("min", out _) && !entry.TryGetProperty("max", out _)
                && !entry.TryGetProperty("mode", out _))
            {
                throw new DomainException($"字段 {label} 的校验规则条目不能为空");
            }
            if (entry.TryGetProperty("mode", out var mode)
                && (mode.ValueKind != JsonValueKind.String || !ValidateModes.Contains(mode.GetString()!)))
            {
                throw new DomainException($"字段 {label} 的校验方式不支持：{mode}");
            }
            if (entry.TryGetProperty("required", out var required)
                && required.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                throw new DomainException($"字段 {label} 的 required 必须是布尔值");
            }
            if (entry.TryGetProperty("message", out var message)
                && (message.ValueKind != JsonValueKind.String || message.GetString()!.Length > 256))
            {
                throw new DomainException($"字段 {label} 的校验提示必须是 256 字以内的字符串");
            }
            if (entry.TryGetProperty("type", out var type)
                && (type.ValueKind != JsonValueKind.String || !ValidateTypes.Contains(type.GetString()!)))
            {
                throw new DomainException($"字段 {label} 的校验类型不支持：{type}");
            }
            if (entry.TryGetProperty("trigger", out var trigger) && !IsValidTrigger(trigger))
            {
                throw new DomainException($"字段 {label} 的校验触发方式不支持：{trigger}");
            }
            if (entry.TryGetProperty("adapter", out var adapter)
                && adapter.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                throw new DomainException($"字段 {label} 的校验器适配标记必须是布尔值");
            }
            if (entry.TryGetProperty("pattern", out var pattern))
            {
                if (pattern.ValueKind != JsonValueKind.String)
                {
                    throw new DomainException($"字段 {label} 的正则必须是字符串");
                }
                var text = pattern.GetString()!;
                if (text.Length == 0 || text.Length > MaxPatternLength)
                {
                    throw new DomainException($"字段 {label} 的正则长度必须在 1~{MaxPatternLength} 之间");
                }
                try
                {
                    _ = new Regex(text, RegexOptions.None, TimeSpan.FromMilliseconds(PatternTimeoutMs));
                }
                catch (ArgumentException)
                {
                    throw new DomainException($"字段 {label} 的正则表达式非法");
                }
            }

            var min = ReadNumber(entry, "min", label);
            var max = ReadNumber(entry, "max", label);
            if (min is { } low && max is { } high && low > high)
            {
                throw new DomainException($"字段 {label} 的校验最小值不能大于最大值");
            }
        }
    }

    /// <summary>
    /// 公式配置形状校验：只允许 expr/strict，表达式走与条件求值相同的语法子集；
    /// 目标字段的类型限制在 <see cref="NonCalculableTypes"/> 之外。
    /// </summary>
    private static void ValidateCalculate(JsonElement calculate, string field)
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
        if (expression.Length > MaxExpressionLength)
        {
            throw new DomainException($"字段 {field} 的公式表达式超过 {MaxExpressionLength} 个字符");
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
}
