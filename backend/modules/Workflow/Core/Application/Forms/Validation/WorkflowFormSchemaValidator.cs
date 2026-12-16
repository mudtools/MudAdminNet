using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Forms.Validation;

/// <summary>
/// 表单结构校验：包装结构、字段/控件白名单、体积/深度/节点数限制、单据编号与远程数据源约束。
/// </summary>
public static class WorkflowFormSchemaValidator
{
    /// <summary>正则长度上限（防止超长模式进入存储与求值）</summary>
    internal const int MaxPatternLength = 512;

    /// <summary>正则求值超时：用户填写的是正则，必须限制回溯时间</summary>
    internal const int PatternTimeoutMs = 200;

    /// <summary>字段名格式：字母/数字/下划线，且以字母或下划线开头</summary>
    internal static readonly Regex FieldPattern = new("^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.Compiled);

    /// <summary>远程数据源键：只允许后台登记的标识，绝不接受 URL</summary>
    private static readonly Regex RemoteSourceKeyPattern = new("^[A-Za-z][A-Za-z0-9_-]{0,63}$", RegexOptions.Compiled);

    /// <summary>远程选择控件允许的属性（地址/请求头/脚本属性一律拒绝）</summary>
    internal static readonly HashSet<string> RemoteSelectPropKeys = new(StringComparer.Ordinal)
    {
        "sourceKey", "placeholder", "disabled", "clearable"
    };

    /// <summary>单据编号规则编码格式（与系统域编码规则校验一致）</summary>
    private static readonly Regex BillRuleCodePattern = new("^[A-Za-z][A-Za-z0-9_]{2,63}$", RegexOptions.Compiled);

    /// <summary>
    /// 允许的控件/布局类型：取自设计器实际产物类型（见 docs/contracts/workflow-form-controls.json），
    /// 由 <c>FormControlManifestTests</c> 锁定与清单一致；不再保留设计器不产出的别名类型。
    /// </summary>
    internal static readonly HashSet<string> AllowedTypes = new(StringComparer.Ordinal)
    {
        "input", "inputNumber", "radio", "checkbox", "select", "switch", "slider", "rate",
        "datePicker", "timePicker", "cascader", "aTreeSelect",
        "userSelect", "deptSelect", "dictSelect", "remoteSelect",
        "upload", "billCode",
        "group", "subForm",
        "fcRow", "col", "div", "fcTitle", "aDivider", "aAlert"
    };

    /// <summary>子表单/分组类型：子规则存放在 props.rule（form-create 运行时组件契约）</summary>
    internal static readonly HashSet<string> SubFormTypes = new(StringComparer.Ordinal) { "group", "subForm" };

    /// <summary>附件上传允许的属性（受控上传：action/onSuccess 等脚本属性一律拒绝）</summary>
    internal static readonly HashSet<string> UploadPropKeys = new(StringComparer.Ordinal)
    {
        "multiple", "maxCount", "accept", "disabled", "placeholder"
    };

    /// <summary>单据编号控件的属性白名单（值由服务端生成并覆盖，客户端不可编辑）</summary>
    internal static readonly HashSet<string> BillCodePropKeys = new(StringComparer.Ordinal)
    {
        "ruleCode", "placeholder", "disabled"
    };

    /// <summary>
    /// 允许的 rule 键（其余键一律拒绝，防止 future 引擎特性被动放行）。
    /// <c>class</c>/<c>id</c> 是 form-create 的原生键；<c>native</c>/<c>wrap</c> 由设计器
    /// 「文字/间距」面板产出（native 表示原生 DOM 渲染，wrap 控制栅格换行）。
    /// </summary>
    private static readonly HashSet<string> AllowedKeys = new(StringComparer.Ordinal)
    {
        "type", "field", "title", "value", "props", "validate", "options", "children",
        "col", "class", "className", "id", "style", "display", "hidden", "control", "prefix",
        "suffix", "info", "native", "wrap", "calculate"
    };

    /// <summary>显式禁止的键（即使出现在允许键的子树内也不放行）</summary>
    private static readonly HashSet<string> ForbiddenKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "html", "raw", "v-html", "script", "iframe", "hook", "computed", "update", "emit",
        "innerHTML", "dangerouslySetInnerHTML"
    };

    /// <summary>
    /// 校验包装结构与白名单；失败抛 <see cref="DomainException"/>（中文文案带字段路径）。
    /// <paramref name="registeredRemoteSources"/> 非空时，remoteSelect 引用的 sourceKey 必须在其中登记。
    /// </summary>
    public static void ValidateSchema(string? json, IReadOnlyCollection<string>? registeredRemoteSources = null)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new DomainException("表单内容不能为空");
        }
        if (Encoding.UTF8.GetByteCount(json) > WorkflowFormRuleValidator.MaxBytes)
        {
            throw new DomainException($"表单内容超过 {WorkflowFormRuleValidator.MaxBytes / 1024}KB 限制");
        }

        using var document = WorkflowFormValueRules.ParseDocument(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new DomainException("表单内容必须是 JSON 对象");
        }
        if (!TryGetInt(root, "schemaVersion", out var schemaVersion)
            || schemaVersion != WorkflowFormRuleValidator.SchemaVersion)
        {
            throw new DomainException($"表单内容 schemaVersion 必须为 {WorkflowFormRuleValidator.SchemaVersion}");
        }
        if (!root.TryGetProperty("engine", out var engine) || engine.ValueKind != JsonValueKind.String
            || !string.Equals(engine.GetString(), WorkflowFormRuleValidator.Engine, StringComparison.Ordinal))
        {
            throw new DomainException($"表单内容 engine 必须为 {WorkflowFormRuleValidator.Engine}");
        }
        if (!root.TryGetProperty("rule", out var rule) || rule.ValueKind != JsonValueKind.Array)
        {
            throw new DomainException("表单内容 rule 必须是数组");
        }

        var nodes = 0;
        var fields = new HashSet<string>(StringComparer.Ordinal);
        var remoteSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ValidateNodes(rule, 1, ref nodes, fields, remoteSources);
        WorkflowFormFieldAccessor.ValidateFieldDescriptors(rule);
        WorkflowFormCalculationEngine.ValidateCalculationGraph(rule);

        if (registeredRemoteSources is not null)
        {
            foreach (var sourceKey in remoteSources)
            {
                if (!registeredRemoteSources.Contains(sourceKey, StringComparer.OrdinalIgnoreCase))
                {
                    throw new DomainException($"表单数据源[{sourceKey}]未在服务端登记，不能保存");
                }
            }
        }
    }

    /// <summary>提取已校验表单中的远程数据源键；损坏内容按空清单处理，不阻断发起中心。</summary>
    public static IReadOnlyCollection<string> ExtractRemoteSourceKeys(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)
            || Encoding.UTF8.GetByteCount(json) > WorkflowFormRuleValidator.MaxRuntimeJsonBytes)
        {
            return [];
        }
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("rule", out var rule)
                || rule.ValueKind != JsonValueKind.Array)
            {
                return [];
            }
            var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectRemoteSourceKeys(rule, sources, 1);
            return sources;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static void CollectRemoteSourceKeys(JsonElement element, HashSet<string> sources, int depth)
    {
        if (depth > WorkflowFormRuleValidator.MaxDepth)
        {
            return;
        }
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                CollectRemoteSourceKeys(item, sources, depth + 1);
            }
            return;
        }
        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }
        if (element.TryGetProperty("type", out var type)
            && type.ValueKind == JsonValueKind.String
            && type.GetString() == "remoteSelect"
            && element.TryGetProperty("props", out var props)
            && props.ValueKind == JsonValueKind.Object
            && props.TryGetProperty("sourceKey", out var sourceKey)
            && sourceKey.ValueKind == JsonValueKind.String
            && sourceKey.GetString() is { } key
            && RemoteSourceKeyPattern.IsMatch(key))
        {
            sources.Add(key);
        }
        foreach (var property in element.EnumerateObject())
        {
            CollectRemoteSourceKeys(property.Value, sources, depth + 1);
        }
    }

    private static void ValidateNodes(JsonElement nodes, int depth, ref int count, HashSet<string> fields,
        HashSet<string> remoteSources, bool allowPrimitives = true, bool allowCalculate = true,
        bool insideSubForm = false, bool validateControlTargets = true)
    {
        if (validateControlTargets)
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
                if (!allowPrimitives)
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
