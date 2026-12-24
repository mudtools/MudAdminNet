using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MudAdmin.Modules.Workflow.Application.Forms.Validation;

/// <summary>
/// 表单结构校验：包装结构、字段/控件白名单、体积/深度/节点数限制、单据编号与远程数据源约束。
/// 节点遍历部分在同 partial 的 WorkflowFormSchemaValidator.Nodes.cs。
/// </summary>
public static partial class WorkflowFormSchemaValidator
{
    /// <summary>正则长度上限（防止超长模式进入存储与求值）</summary>
    internal const int MaxPatternLength = 512;

    /// <summary>正则求值超时：用户填写的是正则，必须限制回溯时间</summary>
    internal const int PatternTimeoutMs = 200;

    /// <summary>字段名格式：字母/数字/下划线，且以字母或下划线开头</summary>
    internal static readonly Regex FieldPattern = GetFieldPattern();

    /// <summary>远程数据源键：只允许后台登记的标识，绝不接受 URL</summary>
    private static readonly Regex RemoteSourceKeyPattern = GetRemoteSourceKeyPattern();

    /// <summary>远程选择控件允许的属性（地址/请求头/脚本属性一律拒绝）</summary>
    internal static readonly HashSet<string> RemoteSelectPropKeys = new(StringComparer.Ordinal)
    {
        "sourceKey", "placeholder", "disabled", "clearable"
    };

    /// <summary>单据编号规则编码格式（与系统域编码规则校验一致）</summary>
    private static readonly Regex BillRuleCodePattern = GetBillRuleCodePattern();

    /// <summary>
    /// 允许的控件/布局类型：取自设计器实际产物类型（见 docs/contracts/workflow-form-controls.json），
    /// 由 <c>FormControlManifestTests</c> 锁定与清单一致；不再保留设计器不产出的别名类型。
    /// </summary>
    internal static readonly HashSet<string> AllowedTypes =
    [
        with(StringComparer.Ordinal),
        "input", "inputNumber", "radio", "checkbox", "select", "switch", "slider", "rate",
        "datePicker", "timePicker", "cascader", "aTreeSelect",
        "userSelect", "deptSelect", "dictSelect", "remoteSelect",
        "upload", "billCode",
        "group", "subForm",
        "fcRow", "col", "div", "fcTitle", "aDivider", "aAlert"
    ];

    /// <summary>子表单/分组类型：子规则存放在 props.rule（form-create 运行时组件契约）</summary>
    internal static readonly HashSet<string> SubFormTypes = [with(StringComparer.Ordinal), "group", "subForm"];

    /// <summary>附件上传允许的属性（受控上传：action/onSuccess 等脚本属性一律拒绝）</summary>
    internal static readonly HashSet<string> UploadPropKeys =
    [
        with(StringComparer.Ordinal),         "multiple", "maxCount", "accept", "disabled", "placeholder"
    ];

    /// <summary>单据编号控件的属性白名单（值由服务端生成并覆盖，客户端不可编辑）</summary>
    internal static readonly HashSet<string> BillCodePropKeys =
    [
        with(StringComparer.Ordinal),         "ruleCode", "placeholder", "disabled"
    ];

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
        ValidateNodes(rule, 1, ref nodes, fields, remoteSources, RootProfile);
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

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.Compiled)]
    private static partial Regex GetFieldPattern();
    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_-]{0,63}$", RegexOptions.Compiled)]
    private static partial Regex GetRemoteSourceKeyPattern();
    [GeneratedRegex("^[A-Za-z][A-Za-z0-9_]{2,63}$", RegexOptions.Compiled)]
    private static partial Regex GetBillRuleCodePattern();
}
