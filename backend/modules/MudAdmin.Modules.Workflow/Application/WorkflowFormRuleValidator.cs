using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>
/// 在线表单 rule JSON 校验器（唯一服务端入口）：
/// 1) <see cref="ValidateSchema"/>：保存/发布时校验包装结构与白名单（类型、键、字段名、体积、深度、节点数）；
/// 2) <see cref="ValidateData"/>：发起/办理时校验提交数据（必填、未知字段、类型）；
/// 3) <see cref="ExtractFields"/>：从 rule 中提取字段元数据供设计器字段权限下拉；
/// 4) <see cref="ApplyFieldPermissions"/>：办理时按节点字段权限剥离 hidden、覆盖 readonly。
///
/// 契约与前端 <c>rule-schema.ts</c> 共用 <c>workflow-rule-fixture.json</c> 样例，两侧各自锁定。
/// 本类不执行任何表达式、脚本或动态类型，纯结构校验。
/// </summary>
public static partial class WorkflowFormRuleValidator
{
    /// <summary>包装版本</summary>
    public const int SchemaVersion = 1;

    /// <summary>引擎标识</summary>
    public const string Engine = "form-create";

    /// <summary>保存/发布时 rule JSON 最大字节数</summary>
    public const int MaxBytes = 256 * 1024;

    /// <summary>运行期解析原始表单 JSON 的最大字节数（先限体积，再分配 JsonDocument）</summary>
    public const int MaxRuntimeJsonBytes = 1024 * 1024;

    /// <summary>最大嵌套深度</summary>
    public const int MaxDepth = 20;

    /// <summary>最大节点数</summary>
    public const int MaxNodes = 500;

    private static readonly Regex FieldPattern = new("^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.Compiled);

    /// <summary>远程数据源键：只允许后台登记的标识，绝不接受 URL</summary>
    private static readonly Regex RemoteSourceKeyPattern = new("^[A-Za-z][A-Za-z0-9_-]{0,63}$", RegexOptions.Compiled);

    /// <summary>远程选择控件允许的属性（地址/请求头/脚本属性一律拒绝）</summary>
    private static readonly HashSet<string> RemoteSelectPropKeys = new(StringComparer.Ordinal)
    {
        "sourceKey", "placeholder", "disabled", "clearable"
    };

    /// <summary>单据编号规则编码格式（与系统域编码规则校验一致）</summary>
    private static readonly Regex BillRuleCodePattern = new("^[A-Za-z][A-Za-z0-9_]{2,63}$", RegexOptions.Compiled);

    /// <summary>
    /// 允许的控件/布局类型：取自设计器实际产物类型（见 docs/contracts/workflow-form-controls.json），
    /// 由 <c>FormControlManifestTests</c> 锁定与清单一致；不再保留设计器不产出的别名类型。
    /// </summary>
    private static readonly HashSet<string> AllowedTypes = new(StringComparer.Ordinal)
    {
        "input", "inputNumber", "radio", "checkbox", "select", "switch", "slider", "rate",
        "datePicker", "timePicker", "cascader", "aTreeSelect",
        "userSelect", "deptSelect", "dictSelect", "remoteSelect",
        "upload", "billCode",
        "group", "subForm",
        "fcRow", "col", "div", "fcTitle", "aDivider", "aAlert"
    };

    /// <summary>子表单/分组类型：子规则存放在 props.rule（form-create 运行时组件契约）</summary>
    private static readonly HashSet<string> SubFormTypes = new(StringComparer.Ordinal) { "group", "subForm" };

    /// <summary>附件上传允许的属性（受控上传：action/onSuccess 等脚本属性一律拒绝）</summary>
    private static readonly HashSet<string> UploadPropKeys = new(StringComparer.Ordinal)
    {
        "multiple", "maxCount", "accept", "disabled", "placeholder"
    };

    /// <summary>单据编号控件的属性白名单（值由服务端生成并覆盖，客户端不可编辑）</summary>
    private static readonly HashSet<string> BillCodePropKeys = new(StringComparer.Ordinal)
    {
        "ruleCode", "placeholder", "disabled"
    };

    /// <summary>声明式联动条目允许的键（词表见 docs/contracts/workflow-form-controls.json 的 control 段）</summary>
    private static readonly HashSet<string> ControlKeys = new(StringComparer.Ordinal)
    {
        "value", "rule", "method", "condition"
    };

    /// <summary>声明式联动 method 白名单：缺省表示显隐切换，其余为显式效果</summary>
    private static readonly HashSet<string> ControlMethods = new(StringComparer.Ordinal)
    {
        "disabled", "display", "required"
    };

    /// <summary>声明式联动 condition 白名单（只支持可静态求值的比较）</summary>
    private static readonly HashSet<string> ControlConditions = new(StringComparer.Ordinal)
    {
        "==", "!=", ">", ">=", "<", "<=", "in", "notIn", "empty", "notEmpty"
    };

    /// <summary>字段校验条目允许的键（词表见共享清单 validate 段：required/pattern/min/max 参与服务端兜底）</summary>
    private static readonly HashSet<string> ValidationKeys = new(StringComparer.Ordinal)
    {
        "required", "pattern", "min", "max", "message", "trigger", "type", "mode", "adapter"
    };

    /// <summary>字段校验 mode 白名单：设计器写法在保存前归一化，服务端同样识别，保证 JSON 直填可用</summary>
    private static readonly HashSet<string> ValidateModes = new(StringComparer.Ordinal)
    {
        "required", "notRequired", "pattern", "min", "max"
    };

    /// <summary>字段校验 type 提示白名单（async-validator 类型名，仅影响运行时提示）</summary>
    private static readonly HashSet<string> ValidateTypes = new(StringComparer.Ordinal)
    {
        "string", "number", "integer", "float", "boolean", "array"
    };

    /// <summary>字段校验触发时机白名单</summary>
    private static readonly HashSet<string> ValidateTriggers = new(StringComparer.Ordinal)
    {
        "blur", "change", "submit"
    };

    /// <summary>公式配置条目允许的键（词表见共享清单 calculate 段）</summary>
    private static readonly HashSet<string> CalculationKeys = new(StringComparer.Ordinal)
    {
        "expr", "strict"
    };

    /// <summary>公式表达式最大长度</summary>
    public const int MaxExpressionLength = 512;

    /// <summary>支持公式的计算字段类型：标量控件；布局/附件/数组容器一律拒绝</summary>
    private static readonly HashSet<string> NonCalculableTypes = new(StringComparer.Ordinal)
    {
        "upload", "group", "subForm", "checkbox", "slider",
        "fcRow", "col", "div", "fcTitle", "aDivider", "aAlert"
    };

    /// <summary>正则长度上限（防止超长模式进入存储与求值）</summary>
    private const int MaxPatternLength = 512;

    /// <summary>正则求值超时：用户填写的是正则，必须限制回溯时间</summary>
    private const int PatternTimeoutMs = 200;

    /// <summary>清单中的开放类型（供契约测试比对）</summary>
    public static IReadOnlySet<string> AllowedControlTypes => AllowedTypes;

    /// <summary>单据编号控件属性词表（供契约测试比对共享清单）</summary>
    public static IReadOnlySet<string> AllowedBillCodePropKeys => BillCodePropKeys;

    /// <summary>联动 method 词表（供契约测试比对共享清单）</summary>
    public static IReadOnlySet<string> DeclarativeControlMethods => ControlMethods;

    /// <summary>联动 condition 词表（供契约测试比对共享清单）</summary>
    public static IReadOnlySet<string> DeclarativeControlConditions => ControlConditions;

    /// <summary>字段校验词表（供契约测试比对共享清单）</summary>
    public static IReadOnlySet<string> AllowedValidationKeys => ValidationKeys;

    /// <summary>字段校验 mode 词表（供契约测试比对共享清单）</summary>
    public static IReadOnlySet<string> AllowedValidationModes => ValidateModes;

    /// <summary>字段校验 type 词表（供契约测试比对共享清单）</summary>
    public static IReadOnlySet<string> AllowedValidationTypes => ValidateTypes;

    /// <summary>字段校验 trigger 词表（供契约测试比对共享清单）</summary>
    public static IReadOnlySet<string> AllowedValidationTriggers => ValidateTriggers;

    /// <summary>公式配置词表（供契约测试比对共享清单）</summary>
    public static IReadOnlySet<string> AllowedCalculationKeys => CalculationKeys;

    /// <summary>公式函数词表（供契约测试比对共享清单）</summary>
    public static IReadOnlySet<string> AllowedFormulaFunctions => WorkflowCondition.SupportedFunctions;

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
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxBytes)
        {
            throw new DomainException($"表单内容超过 {MaxBytes / 1024}KB 限制");
        }

        using var document = ParseDocument(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new DomainException("表单内容必须是 JSON 对象");
        }
        if (!TryGetInt(root, "schemaVersion", out var schemaVersion) || schemaVersion != SchemaVersion)
        {
            throw new DomainException($"表单内容 schemaVersion 必须为 {SchemaVersion}");
        }
        if (!root.TryGetProperty("engine", out var engine) || engine.ValueKind != JsonValueKind.String
            || !string.Equals(engine.GetString(), Engine, StringComparison.Ordinal))
        {
            throw new DomainException($"表单内容 engine 必须为 {Engine}");
        }
        if (!root.TryGetProperty("rule", out var rule) || rule.ValueKind != JsonValueKind.Array)
        {
            throw new DomainException("表单内容 rule 必须是数组");
        }

        var nodes = 0;
        var fields = new HashSet<string>(StringComparer.Ordinal);
        var remoteSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        ValidateNodes(rule, 1, ref nodes, fields, remoteSources);
        ValidateCalculationGraph(rule);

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

    /// <summary>
    /// 校验提交数据：未知字段拒绝、必填校验、基础类型匹配。
    /// <paramref name="hiddenFields"/> 中的字段跳过表单自身必填（节点隐藏优先）；
    /// <paramref name="requiredFields"/> 为节点追加的必填字段（四态权限 required），按路径取值；
    /// <paramref name="rowControls"/> 为子表单行级联动约束（行内隐藏/必填）。
    /// </summary>
    public static void ValidateData(string? json, IReadOnlyDictionary<string, object?>? data,
        IReadOnlyCollection<string>? hiddenFields = null, IReadOnlyCollection<string>? requiredFields = null,
        IReadOnlyList<RowControlRule>? rowControls = null)
    {
        if (string.IsNullOrEmpty(json))
        {
            return;
        }

        using var document = ParseDocument(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("rule", out var rule)
            || rule.ValueKind != JsonValueKind.Array)
        {
            throw new DomainException("表单内容格式非法，无法校验表单数据");
        }

        var level = new List<FieldNode>();
        CollectFieldNodes(rule, level);

        var submitted = data ?? new Dictionary<string, object?>();
        var hidden = new HashSet<string>(hiddenFields ?? [], StringComparer.OrdinalIgnoreCase);
        var rows = rowControls is { Count: > 0 } ? rowControls : null;
        ValidateLevel(level, submitted, null, hidden, rows);

        foreach (var path in requiredFields ?? [])
        {
            if (hidden.Contains(path))
            {
                continue; // 同一节点既隐藏又必填时隐藏优先
            }
            // 子表单按行展开：行内联动隐藏的行跳过，其余任一行缺值即视为必填未满足
            if (!IsPathPresent(submitted, path.Split('.', StringSplitOptions.RemoveEmptyEntries), 0, null, rows,
                    string.Empty))
            {
                throw new DomainException($"字段 {path} 为必填项");
            }
        }

        foreach (var rowRule in rows ?? [])
        {
            if (!rowRule.Required || rowRule.Hidden || hidden.Contains(rowRule.Path))
            {
                continue;
            }
            if (!IsRowPathPresent(submitted, rowRule.Path, rowRule.RowPath))
            {
                throw new DomainException($"字段 {rowRule.Path} 为必填项");
            }
        }
    }

    /// <summary>按声明层级校验一层数据（根层与子表单行共用；子表嵌套由节点 Children 递进）</summary>
    /// <param name="rowPath">当前行上下文（自上而下的 group 行号，形如 "0.2"；根层为空）</param>
    private static void ValidateLevel(IReadOnlyList<FieldNode> nodes, object? data, string? parentPath,
        IReadOnlySet<string> hidden, IReadOnlyList<RowControlRule>? rowControls = null, string rowPath = "")
    {
        if (ToObjectValues(data) is not { } values)
        {
            throw new DomainException($"字段 {parentPath ?? "表单"} 的值必须是对象");
        }

        foreach (var key in values.Keys)
        {
            if (!nodes.Any(node => string.Equals(node.Name, key, StringComparison.Ordinal)))
            {
                throw new DomainException($"字段 {JoinPath(parentPath, key)} 未在表单中声明，拒绝提交");
            }
        }

        foreach (var node in nodes)
        {
            var path = JoinPath(parentPath, node.Name);
            var hiddenHere = hidden.Contains(path) || IsRowHidden(rowControls, path, rowPath);
            var exists = values.TryGetValue(node.Name, out var value) && !IsEmpty(value);
            // 服务端托管字段（单据编号）由取号流程填充，缺值不按必填拦截，校验规则也不适用
            if (!exists && node.ServerOwned)
            {
                continue;
            }
            if (node.Required && !exists && !hiddenHere)
            {
                throw new DomainException($"字段 {path} 为必填项");
            }
            if (!exists)
            {
                continue;
            }
            if (!TypeMatches(node.Type, value))
            {
                throw new DomainException($"字段 {path} 的值类型与控件 {node.Type} 不匹配");
            }
            if (node.ServerOwned)
            {
                continue;
            }
            ApplyValidationRules(path, value, node.Rules);
            if (string.Equals(node.Type, "upload", StringComparison.Ordinal))
            {
                ValidateAttachmentRows(path, value);
                continue;
            }
            if (node.Children.Count == 0)
            {
                continue;
            }
            if (string.Equals(node.Type, "group", StringComparison.Ordinal))
            {
                var rows = ToArrayValues(value) ?? throw new DomainException($"字段 {path} 的值必须是数组");
                for (var index = 0; index < rows.Count; index++)
                {
                    if (ToObjectValues(rows[index]) is not { } rowValues)
                    {
                        throw new DomainException($"字段 {path} 的每一行必须是对象");
                    }
                    ValidateLevel(node.Children, rowValues, path, hidden, rowControls, AppendRowPath(rowPath, index));
                }
            }
            else
            {
                ValidateLevel(node.Children, value, path, hidden, rowControls, rowPath);
            }
        }
    }

    private static bool IsRowHidden(IReadOnlyList<RowControlRule>? rowControls, string path, string rowPath)
        => rowControls is not null
           && rowControls.Any(rule => rule.Hidden
                                      && string.Equals(rule.Path, path, StringComparison.Ordinal)
                                      && string.Equals(rule.RowPath, rowPath, StringComparison.Ordinal));

    /// <summary>提取字段元数据（递归 children，路径用 parent.child）</summary>
    public static IReadOnlyList<FlowFormFieldVo> ExtractFields(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        using var document = ParseDocument(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("rule", out var rule)
            || rule.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var result = new List<FlowFormFieldVo>();
        WalkFields(rule, null, result);
        return result;
    }

    /// <summary>
    /// 按节点字段权限处理提交数据：
    /// <c>hidden</c> 剥离；<c>readonly</c> 有历史值覆盖、无历史值剥离（包括子表新增行）；
    /// 键按 <see cref="ExtractFields"/> 的 Path 解析，嵌套对象按需转为可变字典。
    /// </summary>
    public static Dictionary<string, object?> ApplyFieldPermissions(
        IReadOnlyDictionary<string, object?>? submitted,
        IReadOnlyDictionary<string, string> permissions,
        IReadOnlyDictionary<string, object?>? previous)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (submitted is not null)
        {
            foreach (var (key, value) in submitted)
            {
                result[key] = value;
            }
        }
        if (permissions.Count == 0)
        {
            return result;
        }

        var hiddenPaths = permissions
            .Where(item => string.Equals(item.Value, WorkflowFormFieldPermissionConfig.Hidden,
                StringComparison.OrdinalIgnoreCase))
            .Select(item => item.Key)
            .ToArray();
        // 先回填只读字段，最后统一剥离隐藏字段；隐藏父级优先于任何后代只读配置，
        // 只读父级回填的历史对象也不能重新带回已隐藏的后代。
        foreach (var (field, mode) in permissions)
        {
            if (string.Equals(mode, WorkflowFormFieldPermissionConfig.Readonly, StringComparison.OrdinalIgnoreCase)
                && !IsPathHidden(field, hiddenPaths))
            {
                SetByPath(result, previous, field);
            }
        }
        foreach (var field in hiddenPaths)
        {
            RemoveByPath(result, field);
        }
        return result;
    }

    private static bool IsPathHidden(string path, IEnumerable<string> hiddenPaths)
        => hiddenPaths.Any(hidden => string.Equals(path, hidden, StringComparison.OrdinalIgnoreCase)
                                     || path.StartsWith(hidden + ".", StringComparison.OrdinalIgnoreCase));
}
