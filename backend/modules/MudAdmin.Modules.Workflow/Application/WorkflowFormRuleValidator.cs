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
public static class WorkflowFormRuleValidator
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

    /// <summary>
    /// 声明式联动服务端兜底（只认声明式条目，不执行任何函数）：
    /// 按控制字段当前值求值——缺省/display 条目条件不满足即剥离目标字段（hidden 优先于 required），
    /// required 匹配时返回追加必填，disabled 匹配时用历史值覆盖目标字段。
    /// 根层字段（布局容器 children 同层展开）与子表单行（group 数组逐行 / subForm 对象）同样处理；
    /// 行内条件先取本行字段，缺省时回退根层字段。
    /// </summary>
    public static ControlApplication ApplyDeclarativeControls(string? json,
        Dictionary<string, object?>? data, IReadOnlyDictionary<string, object?>? previous)
    {
        if (data is null || string.IsNullOrWhiteSpace(json))
        {
            return new ControlApplication([], []);
        }

        using var document = ParseDocument(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("rule", out var rule)
            || rule.ValueKind != JsonValueKind.Array)
        {
            return new ControlApplication([], []);
        }

        var nodes = new List<(string Name, JsonElement Control)>();
        CollectControlNodes(rule, nodes);

        var submitted = CloneContainer(data);
        var working = CloneContainer(data);
        var maxPasses = Math.Max(4, nodes.Count + 1);
        for (var pass = 0; pass < maxPasses; pass++)
        {
            var before = JsonSerializer.Serialize(working);
            var state = ApplyDeclarativeControlPass(rule, nodes, working, previous);
            if (JsonSerializer.Serialize(working) != before)
            {
                continue;
            }

            var result = MergePreservingSnapshot(submitted, working);
            foreach (var field in state.ReadOnly)
            {
                SetByPath(result, working, field);
            }
            foreach (var row in state.ReadOnlyRows)
            {
                RemoveRowField(result, row.Path, row.RowPath);
            }
            foreach (var field in state.Application.Hidden)
            {
                RemoveByPath(result, field);
            }
            foreach (var row in state.RowControls.Where(item => item.Hidden))
            {
                RemoveRowField(result, row.Path, row.RowPath);
            }
            data.Clear();
            foreach (var (key, value) in result)
            {
                data[key] = value;
            }
            return state.Application;
        }
        // 隐藏/禁用会改写后续判断值，必须迭代到不动点；循环规则不能带病提交。
        throw new DomainException("表单联动规则未收敛，请检查循环显隐配置");
    }

    private static (ControlApplication Application, IReadOnlyList<string> ReadOnly,
        IReadOnlyList<RowControlRule> RowControls, IReadOnlyList<RowControlRule> ReadOnlyRows)
        ApplyDeclarativeControlPass(JsonElement rule, List<(string Name, JsonElement Control)> nodes,
            Dictionary<string, object?> data, IReadOnlyDictionary<string, object?>? previous)
    {
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        var visible = new HashSet<string>(StringComparer.Ordinal);
        var required = new HashSet<string>(StringComparer.Ordinal);
        var readOnly = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, control) in nodes)
        {
            var value = data.TryGetValue(name, out var current) ? current : null;
            foreach (var entry in control.EnumerateArray())
            {
                if (!entry.TryGetProperty("rule", out var targets) || targets.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }
                var matches = EvaluateControlEntry(entry, value);
                var method = entry.TryGetProperty("method", out var methodElement)
                             && methodElement.ValueKind == JsonValueKind.String
                    ? methodElement.GetString()
                    : null;
                foreach (var target in targets.EnumerateArray())
                {
                    if (target.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }
                    var field = target.GetString()!;
                    if (method is null or "display")
                    {
                        if (matches)
                        {
                            visible.Add(field);
                        }
                        else
                        {
                            hidden.Add(field);
                        }
                    }
                    else if (matches && method == "required")
                    {
                        required.Add(field);
                    }
                    else if (matches && method == "disabled")
                    {
                        readOnly.Add(field);
                    }
                }
            }
        }

        var hiddenFields = hidden.Where(field => !visible.Contains(field)).ToArray();
        var hiddenSet = new HashSet<string>(hiddenFields, StringComparer.Ordinal);
        foreach (var field in readOnly.Where(field => !IsPathHidden(field, hiddenSet)))
        {
            SetByPath(data, previous, field);
        }
        foreach (var field in hiddenFields)
        {
            RemoveByPath(data, field);
        }
        var requiredFields = required.Where(field => !hiddenSet.Contains(field)).ToArray();
        var (rowControls, readOnlyRows) = ApplyRowControls(rule, data, previous);
        return (new ControlApplication(hiddenFields, requiredFields, rowControls),
            readOnly.Where(field => !IsPathHidden(field, hiddenSet)).ToArray(), rowControls, readOnlyRows);
    }

    private static Dictionary<string, object?> CloneContainer(Dictionary<string, object?> source)
        => new(source.ToDictionary(item => item.Key, item => CloneValue(item.Value)), StringComparer.Ordinal);

    private static object? CloneValue(object? value)
    {
        if (ToObjectValues(value) is { } map)
        {
            return map.ToDictionary(item => item.Key, item => CloneValue(item.Value), StringComparer.Ordinal);
        }
        if (ToArrayValues(value) is { } rows)
        {
            return rows.Select(CloneValue).ToList();
        }
        return value;
    }

    private static Dictionary<string, object?> MergePreservingSnapshot(
        IReadOnlyDictionary<string, object?> submitted, IReadOnlyDictionary<string, object?> normalized)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, original) in submitted)
        {
            result[key] = CloneValue(original);
        }
        foreach (var (key, current) in normalized)
        {
            result[key] = result.TryGetValue(key, out var original)
                ? MergeValue(original, current)
                : CloneValue(current);
        }
        return result;
    }

    private static object? MergeValue(object? original, object? normalized)
    {
        if (ToObjectValues(original) is { } originalMap && ToObjectValues(normalized) is { } normalizedMap)
        {
            return MergePreservingSnapshot(originalMap, normalizedMap);
        }
        if (ToArrayValues(original) is { } originalRows && ToArrayValues(normalized) is { } normalizedRows)
        {
            return originalRows.Select((row, index) => index < normalizedRows.Count
                ? MergeValue(row, normalizedRows[index])
                : CloneValue(row)).ToList();
        }
        return CloneValue(normalized);
    }

    /// <summary>
    /// 声明式联动兜底结果：被隐藏（已从数据剥离）与需追加必填的字段名；
    /// <see cref="Rows"/> 记录子表单行级约束（<see cref="RowControlRule.RowPath"/> 为自上而下的行号）。
    /// </summary>
    public sealed record ControlApplication(IReadOnlyList<string> Hidden, IReadOnlyList<string> Required,
        IReadOnlyList<RowControlRule>? Rows = null);

    /// <summary>
    /// 子表单行级联动约束：<see cref="Path"/> 为「子表字段.子字段」完整路径，
    /// <see cref="RowPath"/> 为从最外层子表起逐层下钻的行号（形如 "0.2"，subForm 不占行号）。
    /// </summary>
    public readonly record struct RowControlRule(string Path, string RowPath, bool Hidden, bool Required);

    /// <summary>
    /// 子表单行内联动：group 按数组逐行、subForm 按对象单行求值；嵌套子表逐层递归。
    /// 与根层一致——display 不满足剥离、required 匹配追加、disabled 匹配回填历史行值；
    /// 行内条件优先取本行字段，缺省时回退根层字段。
    /// </summary>
    private static (IReadOnlyList<RowControlRule> Controls, IReadOnlyList<RowControlRule> ReadOnly)
        ApplyRowControls(JsonElement rule, Dictionary<string, object?> data,
            IReadOnlyDictionary<string, object?>? previous)
    {
        var result = new List<RowControlRule>();
        var readOnly = new List<RowControlRule>();
        ApplyRowControlLevel(rule, data, previous, data, null, string.Empty, result, readOnly);
        return (result, readOnly);
    }

    private static void ApplyRowControlLevel(JsonElement nodes, Dictionary<string, object?> data,
        IReadOnlyDictionary<string, object?>? previous, Dictionary<string, object?> root, string? parentPath,
        string rowPath, List<RowControlRule> result, List<RowControlRule> readOnlyResult)
    {
        var containers = new List<(string Field, JsonElement Rules, List<(string Name, JsonElement Control)> Controls)>();
        CollectRowControlContainers(nodes, containers);
        foreach (var (field, rules, controls) in containers)
        {
            var rowSet = GetMutableRowSet(data, field);
            if (rowSet is null)
            {
                continue;
            }
            var rows = rowSet.Rows;
            var previousRows = GetPreviousRowSet(previous, field, rowSet.Single);
            var containerPath = JoinPath(parentPath, field);
            for (var index = 0; index < rows.Count; index++)
            {
                var row = rows[index];
                var previousRow = previousRows is not null && index < previousRows.Count
                    ? previousRows[index]
                    : null;
                // group 每行追加行号；subForm 单对象不占行号，行内约束沿用父级行上下文
                var context = rowSet.Single ? rowPath : AppendRowPath(rowPath, index);
                ApplyRowControlsToRow(controls, row, root, previousRow, containerPath, context, result,
                    readOnlyResult);
                ApplyRowControlLevel(rules, row, previousRow, root, containerPath, context, result,
                    readOnlyResult);
            }
            if (rowSet.Single && rows.Count == 1)
            {
                data[field] = rows[0];
            }
        }
    }

    /// <summary>对单行求值行内 display/required/disabled（visible 覆盖 hidden，hidden 优先于 required）</summary>
    private static void ApplyRowControlsToRow(List<(string Name, JsonElement Control)> controls,
        Dictionary<string, object?> row, Dictionary<string, object?> root,
        IReadOnlyDictionary<string, object?>? previousRow, string containerPath, string rowPath,
        List<RowControlRule> result, List<RowControlRule> readOnlyResult)
    {
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        var visible = new HashSet<string>(StringComparer.Ordinal);
        var required = new HashSet<string>(StringComparer.Ordinal);
        var readOnly = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, control) in controls)
        {
            object? value = row.TryGetValue(name, out var rowValue)
                ? rowValue
                : root.TryGetValue(name, out var rootValue)
                    ? rootValue
                    : null;
            foreach (var entry in control.EnumerateArray())
            {
                if (!entry.TryGetProperty("rule", out var targets) || targets.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }
                var matches = EvaluateControlEntry(entry, value);
                var method = entry.TryGetProperty("method", out var methodElement)
                             && methodElement.ValueKind == JsonValueKind.String
                    ? methodElement.GetString()
                    : null;
                foreach (var target in targets.EnumerateArray())
                {
                    if (target.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }
                    var field = target.GetString()!;
                    if (method is null or "display")
                    {
                        if (matches)
                        {
                            visible.Add(field);
                        }
                        else
                        {
                            hidden.Add(field);
                        }
                    }
                    else if (matches && method == "required")
                    {
                        required.Add(field);
                    }
                    else if (matches && method == "disabled")
                    {
                        readOnly.Add(field);
                    }
                }
            }
        }

        var hiddenFields = hidden.Where(field => !visible.Contains(field)).ToArray();
        var hiddenSet = new HashSet<string>(hiddenFields, StringComparer.Ordinal);
        foreach (var field in readOnly.Where(field => !IsPathHidden(field, hiddenSet)))
        {
            var path = JoinPath(containerPath, field);
            if (previousRow is not null && previousRow.TryGetValue(field, out var previousValue))
            {
                row[field] = previousValue;
            }
            else
            {
                // 新增行或历史行缺少该字段时，客户端提交值一律不可信
                row.Remove(field);
                readOnlyResult.Add(new RowControlRule(path, rowPath, false, false));
            }
        }
        foreach (var field in hiddenFields)
        {
            // 与根层同口径：命中即登记隐藏（字段缺省时静态必填同样跳过）
            row.Remove(field);
            result.Add(new RowControlRule(JoinPath(containerPath, field), rowPath, true, false));
        }
        foreach (var field in required.Where(field => !hiddenSet.Contains(field)))
        {
            result.Add(new RowControlRule(JoinPath(containerPath, field), rowPath, false, true));
        }
    }

    private sealed record MutableRowSet(List<Dictionary<string, object?>> Rows, bool Single);

    /// <summary>取可写的子表行集合：group 数组转换后回写为列表，subForm 对象单行处理</summary>
    private static MutableRowSet? GetMutableRowSet(Dictionary<string, object?> data, string field)
    {
        if (!data.TryGetValue(field, out var raw))
        {
            return null;
        }
        // 先判对象：Dictionary 同时实现 ICollection，直接按数组判断会误把 subForm 拆成键值对行
        if (ToObjectValues(raw) is { } single)
        {
            var map = ToMutableContainer(single) as Dictionary<string, object?>
                      ?? new Dictionary<string, object?>(single, StringComparer.Ordinal);
            return new MutableRowSet([map], true);
        }
        if (ToArrayValues(raw) is { } rows)
        {
            var mutable = new List<Dictionary<string, object?>>(rows.Count);
            var output = new List<object?>(rows.Count);
            foreach (var row in rows)
            {
                if (ToObjectValues(row) is { } map)
                {
                    var converted = ToMutableContainer(map) as Dictionary<string, object?>
                                    ?? new Dictionary<string, object?>(map, StringComparer.Ordinal);
                    mutable.Add(converted);
                    output.Add(converted);
                }
                else
                {
                    // 非对象行原样保留，交给 ValidateData 报「每一行必须是对象」
                    output.Add(row);
                }
            }
            data[field] = output;
            return new MutableRowSet(mutable, false);
        }
        return null;
    }

    /// <summary>历史值中的子表行（与当前行按索引对齐；subForm 只有一行）</summary>
    private static List<Dictionary<string, object?>?>? GetPreviousRowSet(
        IReadOnlyDictionary<string, object?>? previous, string field, bool single)
    {
        if (previous is null || !previous.TryGetValue(field, out var raw))
        {
            return null;
        }
        if (single)
        {
            return ToObjectValues(raw) is { } map
                ? [new Dictionary<string, object?>(map, StringComparer.Ordinal)]
                : null;
        }
        // 非法/空历史行必须保留 null 占位，不能压缩索引后把后续行历史值回填到错误行。
        return ToArrayValues(raw)?
            .Select(row => ToObjectValues(row) is { } map
                ? new Dictionary<string, object?>(map, StringComparer.Ordinal)
                : null)
            .ToList();
    }

    /// <summary>收集本层子表单容器（group/subForm 的 props.rule）中含 control 的字段节点</summary>
    private static void CollectRowControlContainers(JsonElement nodes,
        List<(string Field, JsonElement Rules, List<(string Name, JsonElement Control)> Controls)> target)
    {
        foreach (var node in nodes.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
            {
                CollectRowControlContainers(children, target);
            }
            if (!node.TryGetProperty("type", out var typeElement) || typeElement.ValueKind != JsonValueKind.String
                || !SubFormTypes.Contains(typeElement.GetString()!)
                || !node.TryGetProperty("field", out var fieldElement) || fieldElement.ValueKind != JsonValueKind.String
                || !node.TryGetProperty("props", out var propsElement) || propsElement.ValueKind != JsonValueKind.Object
                || !propsElement.TryGetProperty("rule", out var rules) || rules.ValueKind != JsonValueKind.Array)
            {
                continue;
            }
            var nodesWithControl = new List<(string Name, JsonElement Control)>();
            CollectControlNodes(rules, nodesWithControl);
            // 无直接 control 的容器也要登记：嵌套子表的联动约束由下一层递归发现
            target.Add((fieldElement.GetString()!, rules, nodesWithControl));
        }
    }

    /// <summary>收集根层带 control 的字段节点（布局容器 children 同层展开；子表单 props.rule 属下一层）</summary>
    private static void CollectControlNodes(JsonElement nodes, List<(string Name, JsonElement Control)> target)
    {
        foreach (var node in nodes.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
            {
                CollectControlNodes(children, target);
            }
            if (node.TryGetProperty("field", out var fieldElement) && fieldElement.ValueKind == JsonValueKind.String
                && node.TryGetProperty("control", out var control) && control.ValueKind == JsonValueKind.Array)
            {
                target.Add((fieldElement.GetString()!, control));
            }
        }
    }

    private static bool EvaluateControlEntry(JsonElement entry, object? value)
    {
        var condition = entry.TryGetProperty("condition", out var conditionElement)
                        && conditionElement.ValueKind == JsonValueKind.String
            ? conditionElement.GetString()!
            : "==";
        var expected = entry.TryGetProperty("value", out var expectedElement)
            ? (object?)expectedElement
            : null;
        return condition switch
        {
            "==" => ControlEquals(value, expected),
            "!=" => !ControlEquals(value, expected),
            ">" => ControlCompare(value, expected) is { } gt && gt > 0,
            ">=" => ControlCompare(value, expected) is { } ge && ge >= 0,
            "<" => ControlCompare(value, expected) is { } lt && lt < 0,
            "<=" => ControlCompare(value, expected) is { } le && le <= 0,
            "in" => ControlContains(expected, value),
            "notIn" => !ControlContains(expected, value),
            "empty" => IsEmpty(value),
            "notEmpty" => !IsEmpty(value),
            _ => false
        };
    }

    private static bool ControlEquals(object? left, object? right)
    {
        var leftValue = NormalizeControlValue(left);
        var rightValue = NormalizeControlValue(right);
        if (leftValue is null || rightValue is null)
        {
            return leftValue is null && rightValue is null;
        }
        if (leftValue is decimal leftNumber && rightValue is decimal rightNumber)
        {
            return leftNumber == rightNumber;
        }
        if (leftValue is bool leftFlag && rightValue is bool rightFlag)
        {
            return leftFlag == rightFlag;
        }
        return string.Equals(leftValue as string, rightValue as string, StringComparison.Ordinal);
    }

    private static int? ControlCompare(object? left, object? right)
    {
        var leftValue = NormalizeControlValue(left);
        var rightValue = NormalizeControlValue(right);
        if (leftValue is decimal leftNumber && rightValue is decimal rightNumber)
        {
            return leftNumber.CompareTo(rightNumber);
        }
        if (leftValue is string leftText && rightValue is string rightText)
        {
            return string.CompareOrdinal(leftText, rightText);
        }
        return null;
    }

    private static bool ControlContains(object? expected, object? value)
    {
        if (expected is not JsonElement array || array.ValueKind != JsonValueKind.Array)
        {
            return false;
        }
        foreach (var item in array.EnumerateArray())
        {
            if (ControlEquals(value, item))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>联动比较用的标量归一化：JsonElement/数字/布尔/字符串互认，数组对象按原始文本比较</summary>
    private static object? NormalizeControlValue(object? value) => value switch
    {
        null => null,
        JsonElement element => element.ValueKind switch
        {
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number when element.TryGetDecimal(out var number) => number,
            JsonValueKind.String => element.GetString(),
            _ => element.GetRawText()
        },
        int number => (decimal)number,
        long number => (decimal)number,
        decimal number => number,
        double number => (decimal)number,
        float number => (decimal)number,
        bool flag => flag,
        string text => text,
        _ => value.ToString()
    };

    /// <summary>按 parent.child 路径从数据字典取值（数据值可能是 JSON 元素或嵌套字典）</summary>
    public static bool TryGetValueByPath(IReadOnlyDictionary<string, object?>? data, string path, out object? value)
    {
        value = null;
        if (data is null || string.IsNullOrWhiteSpace(path))
        {
            return false;
        }
        var segments = path.Split('.', StringSplitOptions.RemoveEmptyEntries);
        object? current = data;
        foreach (var segment in segments)
        {
            switch (current)
            {
                case IReadOnlyDictionary<string, object?> map when map.TryGetValue(segment, out var next):
                    current = next;
                    continue;
                case JsonElement element when element.ValueKind == JsonValueKind.Object
                                              && element.TryGetProperty(segment, out var property):
                    current = property;
                    continue;
                default:
                    return false;
            }
        }
        value = current;
        return true;
    }

    /// <summary>按路径剥离字段；数组（子表单行）不消耗路径段，逐行处理</summary>
    private static void RemoveByPath(Dictionary<string, object?> data, string path)
        => RemoveByPath(data, path.Split('.', StringSplitOptions.RemoveEmptyEntries), 0);

    private static bool RemoveByPath(object? container, string[] segments, int index)
    {
        if (index >= segments.Length)
        {
            return false;
        }
        switch (container)
        {
            case Dictionary<string, object?> map:
                if (index == segments.Length - 1)
                {
                    return map.Remove(segments[index]);
                }
                if (!map.TryGetValue(segments[index], out var child)
                    || ToMutableContainer(child) is not { } nested)
                {
                    return false;
                }
                map[segments[index]] = nested;
                return RemoveByPath(nested, segments, index + 1);
            case List<object?> rows:
                var removed = false;
                for (var row = 0; row < rows.Count; row++)
                {
                    if (ToMutableContainer(rows[row]) is not { } item)
                    {
                        continue;
                    }
                    rows[row] = item;
                    removed |= RemoveByPath(item, segments, index);
                }
                return removed;
            default:
                return false;
        }
    }

    private static void RemoveRowField(Dictionary<string, object?> data, string path, string rowPath)
        => RemoveRowField(data, path.Split('.', StringSplitOptions.RemoveEmptyEntries), 0,
            rowPath.Split('.', StringSplitOptions.RemoveEmptyEntries), 0);

    private static bool RemoveRowField(object? container, string[] segments, int segmentIndex,
        string[] rowSegments, int rowIndex)
    {
        if (segmentIndex >= segments.Length)
        {
            return false;
        }
        if (container is List<object?> rows)
        {
            if (rowIndex >= rowSegments.Length || !int.TryParse(rowSegments[rowIndex], out var index)
                || index < 0 || index >= rows.Count || ToMutableContainer(rows[index]) is not { } row)
            {
                return false;
            }
            rows[index] = row;
            return RemoveRowField(row, segments, segmentIndex, rowSegments, rowIndex + 1);
        }
        if (container is not Dictionary<string, object?> map)
        {
            return false;
        }
        if (segmentIndex == segments.Length - 1)
        {
            return map.Remove(segments[segmentIndex]);
        }
        if (!map.TryGetValue(segments[segmentIndex], out var child)
            || ToMutableContainer(child) is not { } nested)
        {
            return false;
        }
        map[segments[segmentIndex]] = nested;
        return RemoveRowField(nested, segments, segmentIndex + 1, rowSegments, rowIndex);
    }

    /// <summary>按路径从历史值覆盖；数组按行号与历史数组对齐（行级只读）</summary>
    private static void SetByPath(Dictionary<string, object?> data, IReadOnlyDictionary<string, object?>? previous,
        string path)
        => SetByPath(data, previous, path.Split('.', StringSplitOptions.RemoveEmptyEntries), 0);

    private static void SetByPath(object? container, object? previous, string[] segments, int index)
    {
        if (index >= segments.Length)
        {
            return;
        }
        var segment = segments[index];
        if (container is List<object?> rows)
        {
            var previousRows = ToArrayValues(previous);
            for (var row = 0; row < rows.Count; row++)
            {
                if (ToMutableContainer(rows[row]) is not { } item)
                {
                    continue;
                }
                rows[row] = item;
                var previousRow = previousRows is not null && row < previousRows.Count ? previousRows[row] : null;
                if (index == segments.Length - 1)
                {
                    if (item is Dictionary<string, object?> itemMap)
                    {
                        if (TryReadProperty(previousRow, segment, out var previousValue))
                        {
                            itemMap[segment] = previousValue;
                        }
                        else
                        {
                            itemMap.Remove(segment);
                        }
                    }
                }
                else
                {
                    SetByPath(item, previousRow, segments, index);
                }
            }
            return;
        }
        if (container is not Dictionary<string, object?> map)
        {
            return;
        }
        if (index == segments.Length - 1)
        {
            if (TryReadProperty(previous, segment, out var value))
            {
                map[segment] = value;
            }
            else
            {
                map.Remove(segment);
            }
            return;
        }
        object? nested;
        if (map.TryGetValue(segment, out var child) && ToMutableContainer(child) is { } mutable)
        {
            nested = mutable;
        }
        else
        {
            // 提交遗漏父容器时，只按历史结构创建空骨架，再由后续路径回填只读字段；
            // 不能整份复制历史对象，否则会把用户遗漏的可写字段一并带回。
            if (!TryReadProperty(previous, segment, out var previousChild)
                || CreateContainerSkeleton(previousChild) is not { } skeleton)
            {
                return;
            }
            nested = skeleton;
        }
        map[segment] = nested;
        TryReadProperty(previous, segment, out var historicalChild);
        SetByPath(nested, historicalChild, segments, index + 1);
    }

    private static object? CreateContainerSkeleton(object? value)
    {
        if (ToObjectValues(value) is not null)
        {
            return new Dictionary<string, object?>(StringComparer.Ordinal);
        }
        if (ToArrayValues(value) is { } rows)
        {
            // null/非法行保留位置，避免子表历史行号错位。
            return rows.Select(row => ToObjectValues(row) is not null
                ? (object?)new Dictionary<string, object?>(StringComparer.Ordinal)
                : null).ToList();
        }
        return null;
    }

    /// <summary>把 JsonElement/字典/集合转换为可写容器（字典与列表，复制一层避免修改调用方数据），其余返回 null</summary>
    private static object? ToMutableContainer(object? value)
        => value switch
        {
            IReadOnlyDictionary<string, object?> map => new Dictionary<string, object?>(map, StringComparer.Ordinal),
            IDictionary<string, object?> dictionary => new Dictionary<string, object?>(dictionary, StringComparer.Ordinal),
            JsonElement element when element.ValueKind == JsonValueKind.Object => element.EnumerateObject()
                .ToDictionary(property => property.Name, property => (object?)property.Value.Clone(),
                    StringComparer.Ordinal),
            JsonElement element when element.ValueKind == JsonValueKind.Array =>
                element.EnumerateArray().Select(item => (object?)item.Clone()).ToList(),
            System.Collections.ICollection collection when value is not string => collection.Cast<object?>().ToList(),
            _ => null
        };

    private static bool TryReadProperty(object? source, string name, out object? value)
    {
        switch (source)
        {
            case IReadOnlyDictionary<string, object?> map when map.TryGetValue(name, out var next):
                value = next;
                return true;
            case JsonElement element when element.ValueKind == JsonValueKind.Object
                                          && element.TryGetProperty(name, out var property):
                value = property;
                return true;
            default:
                value = null;
                return false;
        }
    }

    /// <summary>把流程变量中的 formData（JsonElement）转为可变字典，供权限处理后回写</summary>
    public static Dictionary<string, object?>? ToDataDictionary(object? formData)
    {
        if (formData is null)
        {
            return null;
        }
        if (formData is Dictionary<string, object?> dictionary)
        {
            return new Dictionary<string, object?>(
                dictionary.ToDictionary(item => item.Key, item => ConvertDataValue(item.Value)),
                StringComparer.Ordinal);
        }
        if (formData is JsonElement element && element.ValueKind == JsonValueKind.Object)
        {
            var result = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                result[property.Name] = ConvertJsonValue(property.Value);
            }
            return result;
        }
        return null;
    }

    private static object? ConvertDataValue(object? value)
        => value is JsonElement element ? ConvertJsonValue(element) : value;

    private static object? ConvertJsonValue(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().ToDictionary(
            property => property.Name, property => ConvertJsonValue(property.Value), StringComparer.Ordinal),
        JsonValueKind.Array => element.EnumerateArray().Select(ConvertJsonValue).ToList(),
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number when element.TryGetInt64(out var integer) => integer,
        JsonValueKind.Number when element.TryGetDecimal(out var number) => number,
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Null => null,
        _ => element.Clone()
    };

    private static JsonDocument ParseDocument(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > MaxRuntimeJsonBytes)
        {
            throw new DomainException($"表单 JSON 超过 {MaxRuntimeJsonBytes / 1024 / 1024}MB 限制");
        }
        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException error)
        {
            throw new DomainException($"表单内容不是合法 JSON：{error.Message}");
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

    /// <summary>公式引用与循环校验：引用必须是同层字段、不能自引用、不能成环</summary>
    private static void ValidateCalculationGraph(JsonElement rule)
    {
        var fields = new HashSet<string>(StringComparer.Ordinal);
        var calculations = new Dictionary<string, FormulaDefinition>(StringComparer.Ordinal);
        CollectCalculationNodes(rule, fields, calculations);
        if (calculations.Count == 0)
        {
            return;
        }

        var references = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal);
        foreach (var definition in calculations.Values)
        {
            var current = WorkflowCondition.ExtractReferences(definition.Expression);
            foreach (var reference in current)
            {
                if (string.Equals(reference, definition.Field, StringComparison.Ordinal))
                {
                    throw new DomainException($"字段 {definition.Field} 的公式不能引用自身");
                }
                if (!fields.Contains(reference))
                {
                    throw new DomainException($"字段 {definition.Field} 的公式引用了不存在的字段 {reference}");
                }
            }
            references[definition.Field] = current;
        }

        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in calculations.Keys)
        {
            Visit(field);
        }

        void Visit(string field)
        {
            if (visited.Contains(field) || !calculations.ContainsKey(field))
            {
                return;
            }
            if (!visiting.Add(field))
            {
                throw new DomainException($"字段 {field} 的公式存在循环引用");
            }
            foreach (var reference in references[field])
            {
                Visit(reference);
            }
            visiting.Remove(field);
            visited.Add(field);
        }
    }

    /// <summary>
    /// 服务端公式重算（发起与办理共用）：按依赖顺序计算，引用字段缺失或为空时清除目标值；
    /// strict 模式下提交值必须与重算值一致；隐藏字段不参与重算，也不会被重新写回。
    /// </summary>
    public static void ApplyCalculations(string? json, Dictionary<string, object?>? data,
        IReadOnlyCollection<string>? hiddenFields = null)
    {
        if (data is null || string.IsNullOrWhiteSpace(json))
        {
            return;
        }

        using var document = ParseDocument(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("rule", out var rule)
            || rule.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var fields = new HashSet<string>(StringComparer.Ordinal);
        var calculations = new Dictionary<string, FormulaDefinition>(StringComparer.Ordinal);
        CollectCalculationNodes(rule, fields, calculations);
        if (calculations.Count == 0)
        {
            return;
        }

        var hidden = new HashSet<string>(hiddenFields ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var definition in OrderCalculations(calculations))
        {
            if (hidden.Contains(definition.Field))
            {
                continue;
            }

            var variables = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var (key, value) in data)
            {
                variables[key] = NormalizeControlValue(value);
            }
            var references = WorkflowCondition.ExtractReferences(definition.Expression);
            if (references.Any(reference =>
                    !variables.TryGetValue(reference, out var value) || IsEmpty(value)))
            {
                data.Remove(definition.Field);
                continue;
            }

            object? result;
            try
            {
                result = WorkflowCondition.EvaluateValue(definition.Expression, variables);
            }
            catch (DomainException error)
            {
                throw new DomainException($"字段 {definition.Field} 的公式计算失败：{error.Message}");
            }
            if (result is null)
            {
                data.Remove(definition.Field);
                continue;
            }
            if (definition.Strict && data.TryGetValue(definition.Field, out var submitted)
                && !IsEmpty(submitted) && !FormulaEquals(submitted, result))
            {
                throw new DomainException($"字段 {definition.Field} 的公式计算结果与提交值不一致");
            }
            data[definition.Field] = result;
        }
    }

    private static void CollectCalculationNodes(JsonElement nodes, HashSet<string> fields,
        Dictionary<string, FormulaDefinition> calculations)
    {
        foreach (var node in nodes.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
            {
                CollectCalculationNodes(children, fields, calculations);
            }
            if (!node.TryGetProperty("field", out var fieldElement)
                || fieldElement.ValueKind != JsonValueKind.String)
            {
                continue;
            }
            var field = fieldElement.GetString()!;
            fields.Add(field);
            if (!node.TryGetProperty("calculate", out var calculate)
                || calculate.ValueKind != JsonValueKind.Object
                || !calculate.TryGetProperty("expr", out var expression)
                || expression.ValueKind != JsonValueKind.String)
            {
                continue;
            }
            var strict = calculate.TryGetProperty("strict", out var strictElement)
                         && strictElement.ValueKind == JsonValueKind.True;
            calculations[field] = new FormulaDefinition(field, expression.GetString()!, strict);
        }
    }

    private static IReadOnlyList<FormulaDefinition> OrderCalculations(
        Dictionary<string, FormulaDefinition> calculations)
    {
        var ordered = new List<FormulaDefinition>();
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in calculations.Values)
        {
            Visit(definition);
        }
        return ordered;

        void Visit(FormulaDefinition definition)
        {
            if (visited.Contains(definition.Field))
            {
                return;
            }
            if (!visiting.Add(definition.Field))
            {
                throw new DomainException($"字段 {definition.Field} 的公式存在循环引用");
            }
            foreach (var reference in WorkflowCondition.ExtractReferences(definition.Expression))
            {
                if (calculations.TryGetValue(reference, out var dependency))
                {
                    Visit(dependency);
                }
            }
            visiting.Remove(definition.Field);
            visited.Add(definition.Field);
            ordered.Add(definition);
        }
    }

    private static bool FormulaEquals(object? submitted, object? calculated)
    {
        var left = NormalizeControlValue(submitted);
        var right = NormalizeControlValue(calculated);
        if (left is null || right is null)
        {
            return left is null && right is null;
        }
        if (TryFormulaNumber(left, out var leftNumber) && TryFormulaNumber(right, out var rightNumber))
        {
            return leftNumber == rightNumber;
        }
        if (left is bool leftFlag && right is bool rightFlag)
        {
            return leftFlag == rightFlag;
        }
        return string.Equals(left as string, right as string, StringComparison.Ordinal);
    }

    private static bool TryFormulaNumber(object? value, out decimal number)
    {
        switch (value)
        {
            case decimal typed:
                number = typed;
                return true;
            case int typed:
                number = typed;
                return true;
            case long typed:
                number = typed;
                return true;
            case double typed:
                number = (decimal)typed;
                return true;
            case string text:
                return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out number);
            default:
                number = 0;
                return false;
        }
    }

    private sealed record FormulaDefinition(string Field, string Expression, bool Strict);

    private static bool IsValidTrigger(JsonElement trigger) => trigger.ValueKind switch
    {
        JsonValueKind.String => ValidateTriggers.Contains(trigger.GetString()!),
        JsonValueKind.Array => trigger.GetArrayLength() > 0 && trigger.EnumerateArray().All(item =>
            item.ValueKind == JsonValueKind.String && ValidateTriggers.Contains(item.GetString()!)),
        _ => false
    };

    private static decimal? ReadNumber(JsonElement entry, string name, string label)
    {
        if (!entry.TryGetProperty(name, out var element))
        {
            return null;
        }
        if (element.ValueKind != JsonValueKind.Number || !element.TryGetDecimal(out var value))
        {
            throw new DomainException($"字段 {label} 的校验 {name} 必须是数字");
        }
        return value;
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

    private static string FieldOf(JsonElement node)
        => node.TryGetProperty("field", out var field) && field.ValueKind == JsonValueKind.String
            ? field.GetString()!
            : node.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String
                ? type.GetString()!
                : "unknown";

    /// <summary>单据编号字段（field + 规则编码），供发布校验与发起取号使用</summary>
    public sealed record BillCodeField(string Field, string? RuleCode);

    /// <summary>提取单据编号字段；ruleCode 草稿可空，发布时再校验可用性</summary>
    public static IReadOnlyList<BillCodeField> ExtractBillCodeFields(string? json)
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

        var result = new List<BillCodeField>();
        CollectBillCodeFields(rule, result);
        return result;
    }

    private static void CollectBillCodeFields(JsonElement nodes, List<BillCodeField> target)
    {
        foreach (var node in nodes.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            if (node.TryGetProperty("type", out var typeElement)
                && typeElement.ValueKind == JsonValueKind.String
                && string.Equals(typeElement.GetString(), "billCode", StringComparison.Ordinal)
                && node.TryGetProperty("field", out var fieldElement)
                && fieldElement.ValueKind == JsonValueKind.String)
            {
                string? ruleCode = null;
                if (node.TryGetProperty("props", out var props) && props.ValueKind == JsonValueKind.Object
                    && props.TryGetProperty("ruleCode", out var codeElement)
                    && codeElement.ValueKind == JsonValueKind.String)
                {
                    ruleCode = codeElement.GetString();
                }
                target.Add(new BillCodeField(fieldElement.GetString()!, ruleCode));
            }
            if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
            {
                CollectBillCodeFields(children, target);
            }
            if (node.TryGetProperty("props", out var propsElement) && propsElement.ValueKind == JsonValueKind.Object
                && propsElement.TryGetProperty("rule", out var subRules) && subRules.ValueKind == JsonValueKind.Array)
            {
                CollectBillCodeFields(subRules, target);
            }
        }
    }

    private static void WalkFields(JsonElement nodes, string? parent, List<FlowFormFieldVo> result)
    {
        foreach (var node in nodes.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            var type = node.TryGetProperty("type", out var typeElement) ? typeElement.GetString() : null;
            string? currentPath = parent;
            if (node.TryGetProperty("field", out var fieldElement)
                && fieldElement.ValueKind == JsonValueKind.String)
            {
                var field = fieldElement.GetString()!;
                currentPath = parent is null ? field : $"{parent}.{field}";
                result.Add(new FlowFormFieldVo
                {
                    Field = field,
                    Path = currentPath,
                    Title = node.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String
                        ? title.GetString()
                        : field,
                    Type = type,
                    ServerOwned = string.Equals(type, "billCode", StringComparison.Ordinal)
                });
            }
            if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
            {
                WalkFields(children, currentPath, result);
            }
            if (node.TryGetProperty("props", out var props) && props.ValueKind == JsonValueKind.Object
                && props.TryGetProperty("rule", out var subRules) && subRules.ValueKind == JsonValueKind.Array)
            {
                WalkFields(subRules, currentPath, result);
            }
        }
    }

    /// <summary>
    /// 收集同一数据层级的字段：布局容器的 children 不产生数据层级，展开到当前层级；
    /// 子表单/分组的 props.rule 归属父字段，形成嵌套层级。
    /// </summary>
    private static void CollectFieldNodes(JsonElement nodes, List<FieldNode> target)
    {
        foreach (var node in nodes.EnumerateArray())
        {
            if (node.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
            {
                CollectFieldNodes(children, target);
            }
            if (!node.TryGetProperty("field", out var fieldElement)
                || fieldElement.ValueKind != JsonValueKind.String)
            {
                continue;
            }
            var type = node.TryGetProperty("type", out var typeElement) ? typeElement.GetString() ?? "input" : "input";
            var nested = new List<FieldNode>();
            if (node.TryGetProperty("props", out var props) && props.ValueKind == JsonValueKind.Object
                && props.TryGetProperty("rule", out var subRules) && subRules.ValueKind == JsonValueKind.Array)
            {
                CollectFieldNodes(subRules, nested);
            }
            target.Add(new FieldNode(fieldElement.GetString()!, type, NodeRequired(node), ValidationRulesOf(node),
                nested, string.Equals(type, "billCode", StringComparison.Ordinal)));
        }
    }

    private static bool NodeRequired(JsonElement node)
    {
        if (!node.TryGetProperty("validate", out var validate) || validate.ValueKind != JsonValueKind.Array)
        {
            return false;
        }
        foreach (var item in validate.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            if (item.TryGetProperty("required", out var requiredElement)
                && requiredElement.ValueKind == JsonValueKind.True)
            {
                return true;
            }
            if (item.TryGetProperty("mode", out var mode) && mode.ValueKind == JsonValueKind.String
                && string.Equals(mode.GetString(), "required", StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>解析可服务端兜底的校验规则（required 由 NodeRequired 单独处理，模式写法同样识别）</summary>
    private static IReadOnlyList<ValidationRule> ValidationRulesOf(JsonElement node)
    {
        if (!node.TryGetProperty("validate", out var validate) || validate.ValueKind != JsonValueKind.Array)
        {
            return [];
        }
        var rules = new List<ValidationRule>();
        foreach (var item in validate.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }
            var pattern = item.TryGetProperty("pattern", out var patternElement)
                          && patternElement.ValueKind == JsonValueKind.String
                ? patternElement.GetString()
                : null;
            var min = item.TryGetProperty("min", out var minElement)
                      && minElement.ValueKind == JsonValueKind.Number
                      && minElement.TryGetDecimal(out var low)
                ? low
                : (decimal?)null;
            var max = item.TryGetProperty("max", out var maxElement)
                      && maxElement.ValueKind == JsonValueKind.Number
                      && maxElement.TryGetDecimal(out var high)
                ? high
                : (decimal?)null;
            var message = item.TryGetProperty("message", out var messageElement)
                          && messageElement.ValueKind == JsonValueKind.String
                          && !string.IsNullOrWhiteSpace(messageElement.GetString())
                ? messageElement.GetString()
                : null;
            if (pattern is null && min is null && max is null)
            {
                continue;
            }
            rules.Add(new ValidationRule(pattern, min, max, message));
        }
        return rules;
    }

    private static string JoinPath(string? parent, string name)
        => parent is null ? name : $"{parent}.{name}";

    /// <summary>剩余路径段拼成的完整目标路径（用于行级联动约束定位）</summary>
    private static string TargetPath(string? parentPath, string[] segments, int index)
    {
        var tail = string.Join('.', segments, index, segments.Length - index);
        return parentPath is null ? tail : $"{parentPath}.{tail}";
    }

    /// <summary>追加一层 group 行号（subForm 单对象不占行号）</summary>
    private static string AppendRowPath(string rowPath, int index)
        => rowPath.Length == 0
            ? index.ToString(CultureInfo.InvariantCulture)
            : $"{rowPath}.{index.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>
    /// 路径在数据中存在且非空；数组（子表单行）逐行检查，行内联动隐藏的行跳过。
    /// <paramref name="parentPath"/> 为当前值对应的完整路径（根层为 null），
    /// <paramref name="rowPath"/> 为当前行上下文（与 <see cref="RowControlRule.RowPath"/> 同口径）。
    /// </summary>
    private static bool IsPathPresent(object? value, string[] segments, int index, string? parentPath,
        IReadOnlyList<RowControlRule>? rowControls, string rowPath)
    {
        if (index >= segments.Length)
        {
            return !IsEmpty(value);
        }
        switch (value)
        {
            case JsonElement element when element.ValueKind == JsonValueKind.Object:
                var elementPath = JoinPath(parentPath, segments[index]);
                return element.TryGetProperty(segments[index], out var property)
                       && IsPathPresent(property, segments, index + 1, elementPath, rowControls, rowPath);
            case JsonElement element when element.ValueKind == JsonValueKind.Array:
                var elementTarget = TargetPath(parentPath, segments, index);
                for (var elementRow = 0; elementRow < element.GetArrayLength(); elementRow++)
                {
                    var context = AppendRowPath(rowPath, elementRow);
                    if (IsRowHidden(rowControls, elementTarget, context))
                    {
                        continue;
                    }
                    if (!IsPathPresent(element[elementRow], segments, index, parentPath, rowControls, context))
                    {
                        return false;
                    }
                }
                return true;
            case IReadOnlyDictionary<string, object?> map:
                var mapPath = JoinPath(parentPath, segments[index]);
                return map.TryGetValue(segments[index], out var next)
                       && IsPathPresent(next, segments, index + 1, mapPath, rowControls, rowPath);
            case IDictionary<string, object?> dictionary:
                var dictionaryPath = JoinPath(parentPath, segments[index]);
                return dictionary.TryGetValue(segments[index], out var nextValue)
                       && IsPathPresent(nextValue, segments, index + 1, dictionaryPath, rowControls, rowPath);
            case System.Collections.IEnumerable items when value is not string:
                var enumerableTarget = TargetPath(parentPath, segments, index);
                var itemRow = 0;
                foreach (var item in items)
                {
                    var context = AppendRowPath(rowPath, itemRow);
                    if (!IsRowHidden(rowControls, enumerableTarget, context)
                        && !IsPathPresent(item, segments, index, parentPath, rowControls, context))
                    {
                        return false;
                    }
                    itemRow++;
                }
                return true;
            default:
                return false;
        }
    }

    /// <summary>指定行内路径存在且非空（行不存在或行内联动隐藏视为满足）</summary>
    private static bool IsRowPathPresent(IReadOnlyDictionary<string, object?> data, string path, string rowPath)
    {
        var segments = path.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var rowIndexes = rowPath.Length == 0
            ? Array.Empty<int>()
            : rowPath.Split('.', StringSplitOptions.RemoveEmptyEntries)
                .Select(item => int.TryParse(item, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                    ? parsed
                    : -1)
                .ToArray();
        var position = 0;
        object? current = data;
        for (var index = 0; index < segments.Length; index++)
        {
            if (ToArrayValues(current) is { } rows)
            {
                var rowIndex = position < rowIndexes.Length ? rowIndexes[position++] : -1;
                if (rowIndex < 0 || rowIndex >= rows.Count)
                {
                    return true;
                }
                current = rows[rowIndex];
            }
            if (index == segments.Length - 1)
            {
                return ToObjectValues(current) is { } map && map.TryGetValue(segments[index], out var value)
                       && !IsEmpty(value);
            }
            current = ToObjectValues(current) is { } nextMap && nextMap.TryGetValue(segments[index], out var next)
                ? next
                : null;
            if (current is null)
            {
                return false;
            }
        }
        return false;
    }

    private static IReadOnlyDictionary<string, object?>? ToObjectValues(object? value)
        => value switch
        {
            IReadOnlyDictionary<string, object?> map => map,
            IDictionary<string, object?> dictionary
                => new Dictionary<string, object?>(dictionary, StringComparer.Ordinal),
            JsonElement element when element.ValueKind == JsonValueKind.Object => element.EnumerateObject()
                .ToDictionary(property => property.Name, property => (object?)property.Value, StringComparer.Ordinal),
            _ => null
        };

    private static IReadOnlyList<object?>? ToArrayValues(object? value)
        => value switch
        {
            JsonElement element when element.ValueKind == JsonValueKind.Array =>
                element.EnumerateArray().Select(item => (object?)item).ToList(),
            IReadOnlyList<object?> list => list,
            // Dictionary 同样实现 ICollection，必须先排除，否则会被误当成键值对数组
            System.Collections.ICollection collection when value is not string
                                                            && value is not System.Collections.IDictionary
                                                            && value is not IReadOnlyDictionary<string, object?>
                => collection.Cast<object?>().ToList(),
            _ => null
        };

    /// <summary>附件字段：数组，每项为 {ossId,name,url} 对象；ossId 必填，拒绝未允许的键</summary>
    private static void ValidateAttachmentRows(string path, object? value)
    {
        if (ToArrayValues(value) is not { } rows)
        {
            return;
        }
        foreach (var row in rows)
        {
            if (ToObjectValues(row) is not { } item)
            {
                throw new DomainException($"字段 {path} 的附件数据格式非法");
            }
            foreach (var key in item.Keys)
            {
                if (key is not ("ossId" or "name" or "url"))
                {
                    throw new DomainException($"字段 {path} 的附件数据包含未允许的键 {key}");
                }
            }
            if (!item.TryGetValue("ossId", out var rawId) || !TryReadOssId(rawId, out var ossId) || ossId <= 0)
            {
                throw new DomainException($"字段 {path} 的附件缺少有效的 ossId");
            }
            if (item.TryGetValue("name", out var name) && !IsAttachmentText(name))
            {
                throw new DomainException($"字段 {path} 的附件名称必须是字符串");
            }
            if (item.TryGetValue("url", out var url) && !IsAttachmentText(url))
            {
                throw new DomainException($"字段 {path} 的附件地址必须是字符串");
            }
        }
    }

    private static bool IsAttachmentText(object? value)
        => value switch
        {
            null => true,
            string => true,
            JsonElement element => element.ValueKind is JsonValueKind.String or JsonValueKind.Null,
            _ => false
        };

    /// <summary>ossId 兼容数字与数字字符串（历史值回填可能是字符串）</summary>
    internal static bool TryReadOssId(object? value, out long ossId)
    {
        ossId = 0;
        return value switch
        {
            JsonElement element when element.ValueKind == JsonValueKind.Number => element.TryGetInt64(out ossId),
            JsonElement element when element.ValueKind == JsonValueKind.String
                => long.TryParse(element.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out ossId),
            string text => long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out ossId),
            int number => (ossId = number) == number,
            long number => (ossId = number) == number,
            decimal number when number == decimal.Truncate(number) && number is >= long.MinValue and <= long.MaxValue
                => (ossId = (long)number) == (long)number,
            _ => false
        };
    }

    private static bool TryGetInt(JsonElement element, string name, out int value)
    {
        value = 0;
        return element.TryGetProperty(name, out var property)
               && property.ValueKind == JsonValueKind.Number
               && property.TryGetInt32(out value);
    }

    /// <summary>
    /// 应用字段校验规则：pattern 只作用于文本值；min/max 对数字按数值、文本按长度、数组按元素数比较。
    /// 值缺失或为空由必填规则处理，这里只校验已填值；规则自带 message 时优先使用。
    /// </summary>
    private static void ApplyValidationRules(string path, object? value, IReadOnlyList<ValidationRule> rules)
    {
        foreach (var rule in rules)
        {
            if (rule.Pattern is { } pattern && TextValueOf(value) is { } text)
            {
                bool matched;
                try
                {
                    matched = Regex.IsMatch(text, pattern, RegexOptions.None,
                        TimeSpan.FromMilliseconds(PatternTimeoutMs));
                }
                catch (RegexMatchTimeoutException)
                {
                    throw new DomainException($"字段 {path} 的校验规则执行超时");
                }
                if (!matched)
                {
                    throw new DomainException(rule.Message ?? $"字段 {path} 格式不正确");
                }
            }
            if ((rule.Min is null && rule.Max is null) || MeasureValue(value) is not { } measure)
            {
                continue;
            }
            if (rule.Min is { } min && measure < min)
            {
                throw new DomainException(rule.Message
                                          ?? $"字段 {path} 不能小于 {min.ToString(CultureInfo.InvariantCulture)}");
            }
            if (rule.Max is { } max && measure > max)
            {
                throw new DomainException(rule.Message
                                          ?? $"字段 {path} 不能大于 {max.ToString(CultureInfo.InvariantCulture)}");
            }
        }
    }

    private static string? TextValueOf(object? value) => value switch
    {
        string text => text,
        JsonElement { ValueKind: JsonValueKind.String } element => element.GetString(),
        _ => null
    };

    /// <summary>规则可比较的度量：数字取值、文本取长度、数组取元素数；其余类型不参与 min/max</summary>
    private static decimal? MeasureValue(object? value) => value switch
    {
        null => null,
        JsonElement element => element.ValueKind switch
        {
            JsonValueKind.Number => element.TryGetDecimal(out var number) ? number : null,
            JsonValueKind.String => element.GetString()!.Length,
            JsonValueKind.Array => element.GetArrayLength(),
            _ => null
        },
        string text => text.Length,
        decimal number => number,
        int number => number,
        long number => number,
        short number => number,
        byte number => number,
        double number when double.IsFinite(number) => Convert.ToDecimal(number, CultureInfo.InvariantCulture),
        float number when float.IsFinite(number) => Convert.ToDecimal(number, CultureInfo.InvariantCulture),
        System.Collections.ICollection collection => collection.Count,
        _ => null
    };

    private static bool IsEmpty(object? value)
    {
        return value switch
        {
            null => true,
            string text => string.IsNullOrWhiteSpace(text),
            JsonElement element => element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
                || (element.ValueKind == JsonValueKind.String && string.IsNullOrWhiteSpace(element.GetString()))
                || (element.ValueKind == JsonValueKind.Array && element.GetArrayLength() == 0),
            System.Collections.ICollection collection => collection.Count == 0,
            _ => false
        };
    }

    private static bool TypeMatches(string type, object? value)
    {
        if (value is null)
        {
            return true;
        }
        var element = value as JsonElement? ?? null;
        var kind = element?.ValueKind;

        return type switch
        {
            "input" or "select" or "radio" or "cascader" or "aTreeSelect"
                or "userSelect" or "deptSelect" or "dictSelect" or "billCode"
                => kind is null or JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False
                   or JsonValueKind.Array
                   || value is string or int or long or decimal or double or bool or System.Collections.ICollection,
            // 远程选择只提交标量（值来自受控数据源的 value 字段）
            "remoteSelect" => kind is JsonValueKind.String or JsonValueKind.Number
                                   or JsonValueKind.True or JsonValueKind.False
                               || value is string or int or long or decimal or double or bool,
            "inputNumber" or "rate" => kind is JsonValueKind.Number || value is int or long or decimal or double,
            "slider" => kind is JsonValueKind.Number or JsonValueKind.Array
                        || value is int or long or decimal or double or System.Collections.ICollection,
            "switch" => kind is JsonValueKind.True or JsonValueKind.False || value is bool,
            "checkbox" => kind is JsonValueKind.Array || value is System.Collections.ICollection,
            // 日期/时间归一化时补了 valueFormat，提交必须是字符串（区间为字符串数组）
            "datePicker" or "timePicker"
                => kind is JsonValueKind.String or JsonValueKind.Array || value is string or System.Collections.ICollection,
            // 附件为文件引用数组（逐项结构由 ValidateAttachmentRows 校验）
            "upload" => kind is JsonValueKind.Array || value is System.Collections.ICollection,
            // 子表单为行数组，分组为对象
            "group" => kind is JsonValueKind.Array || value is System.Collections.ICollection,
            "subForm" => kind is JsonValueKind.Object
                         || value is IReadOnlyDictionary<string, object?> or IDictionary<string, object?>,
            _ => true
        };
    }

    private sealed record ValidationRule(string? Pattern, decimal? Min, decimal? Max, string? Message);

    private sealed record FieldNode(string Name, string Type, bool Required, IReadOnlyList<ValidationRule> Rules,
        IReadOnlyList<FieldNode> Children, bool ServerOwned);
}
