using System.Text.Json;

using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Forms;

/// <summary>
/// 在线表单 rule JSON 校验器（唯一服务端入口）门面：公开签名与嵌套类型保持不变，
/// 实现按职责拆分到 <c>Forms/Validation</c> 下的规则类（结构/数据/联动/公式/值/字段访问）。
///
/// 契约与前端 <c>@mud/workflow/core</c> 的 form-schema 共用 <c>workflow-rule-fixture.json</c> 样例，两侧各自锁定。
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

    /// <summary>公式表达式最大长度</summary>
    public const int MaxExpressionLength = 512;

    /// <summary>清单中的开放类型（供契约测试比对）</summary>
    public static IReadOnlySet<string> AllowedControlTypes => Forms.Validation.WorkflowFormSchemaValidator.AllowedTypes;

    /// <summary>单据编号控件属性词表（供契约测试比对共享清单）</summary>
    public static IReadOnlySet<string> AllowedBillCodePropKeys => Forms.Validation.WorkflowFormSchemaValidator.BillCodePropKeys;

    /// <summary>联动 method 词表（供契约测试比对共享清单）</summary>
    public static IReadOnlySet<string> DeclarativeControlMethods => Forms.Validation.WorkflowFormControlRules.ControlMethods;

    /// <summary>联动 condition 词表（供契约测试比对共享清单）</summary>
    public static IReadOnlySet<string> DeclarativeControlConditions => Forms.Validation.WorkflowFormControlRules.ControlConditions;

    /// <summary>字段校验词表（供契约测试比对共享清单）</summary>
    public static IReadOnlySet<string> AllowedValidationKeys => Forms.Validation.WorkflowFormValueRules.ValidationKeys;

    /// <summary>字段校验 mode 词表（供契约测试比对共享清单）</summary>
    public static IReadOnlySet<string> AllowedValidationModes => Forms.Validation.WorkflowFormValueRules.ValidateModes;

    /// <summary>字段校验 type 词表（供契约测试比对共享清单）</summary>
    public static IReadOnlySet<string> AllowedValidationTypes => Forms.Validation.WorkflowFormValueRules.ValidateTypes;

    /// <summary>字段校验 trigger 词表（供契约测试比对共享清单）</summary>
    public static IReadOnlySet<string> AllowedValidationTriggers => Forms.Validation.WorkflowFormValueRules.ValidateTriggers;

    /// <summary>公式配置词表（供契约测试比对共享清单）</summary>
    public static IReadOnlySet<string> AllowedCalculationKeys => Forms.Validation.WorkflowFormCalculationEngine.CalculationKeys;

    /// <summary>公式函数词表（供契约测试比对共享清单）</summary>
    public static IReadOnlySet<string> AllowedFormulaFunctions => WorkflowCondition.SupportedFunctions;

    /// <summary>单据编号字段（field + 规则编码），供发布校验与发起取号使用</summary>
    public sealed record BillCodeField(string Field, string? RuleCode);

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
    /// 提交数据校验上下文：节点隐藏字段（隐藏优先于必填）、节点追加必填字段与子表单行级联动约束。
    /// 三者都按字段路径生效，合成一个对象避免长参数逐层透传。
    /// </summary>
    public sealed record FormValidationContext(
        IReadOnlyCollection<string>? HiddenFields = null,
        IReadOnlyCollection<string>? RequiredFields = null,
        IReadOnlyList<RowControlRule>? RowControls = null);

    /// <summary>提取已校验表单中的远程数据源键；损坏内容按空清单处理，不阻断发起中心。</summary>
    public static IReadOnlyCollection<string> ExtractRemoteSourceKeys(string? json)
        => Forms.Validation.WorkflowFormSchemaValidator.ExtractRemoteSourceKeys(json);

    /// <summary>
    /// 校验包装结构与白名单；失败抛 <see cref="DomainException"/>（中文文案带字段路径）。
    /// <paramref name="registeredRemoteSources"/> 非空时，remoteSelect 引用的 sourceKey 必须在其中登记。
    /// </summary>
    public static void ValidateSchema(string? json, IReadOnlyCollection<string>? registeredRemoteSources = null)
        => Forms.Validation.WorkflowFormSchemaValidator.ValidateSchema(json, registeredRemoteSources);

    /// <summary>
    /// 校验提交数据：未知字段拒绝、必填校验、基础类型匹配。
    /// <see cref="FormValidationContext"/> 汇总节点隐藏字段、追加必填字段与子表单行级联动约束。
    /// </summary>
    public static void ValidateData(string? json, IReadOnlyDictionary<string, object?>? data,
        FormValidationContext? context = null)
        => Forms.Validation.WorkflowFormDataValidator.ValidateData(json, data, context);

    /// <summary>提取表单字段描述符；附件、条件与字段权限共用同一目录。</summary>
    public static IReadOnlyList<WorkflowFieldDescriptor> ExtractFields(string? json)
        => Forms.Validation.WorkflowFormFieldAccessor.ExtractFields(json);

    /// <summary>提取单据编号字段；ruleCode 草稿可空，发布时再校验可用性</summary>
    public static IReadOnlyList<BillCodeField> ExtractBillCodeFields(string? json)
        => Forms.Validation.WorkflowFormFieldAccessor.ExtractBillCodeFields(json);

    /// <summary>
    /// 按节点字段权限处理提交数据：
    /// <c>hidden</c> 剥离；<c>readonly</c> 有历史值覆盖、无历史值剥离（包括子表新增行）；
    /// 键按 <see cref="ExtractFields"/> 的 Path 解析，嵌套对象按需转为可变字典。
    /// </summary>
    public static Dictionary<string, object?> ApplyFieldPermissions(
        IReadOnlyDictionary<string, object?>? submitted,
        IReadOnlyDictionary<string, string> permissions,
        IReadOnlyDictionary<string, object?>? previous)
        => Forms.Validation.WorkflowFormFieldAccessor.ApplyFieldPermissions(submitted, permissions, previous);

    /// <summary>
    /// 服务端公式重算（发起与办理共用）：按依赖顺序计算，引用字段缺失或为空时清除目标值；
    /// strict 模式下提交值必须与重算值一致；隐藏字段不参与重算，也不会被重新写回。
    /// </summary>
    public static void ApplyCalculations(string? json, Dictionary<string, object?>? data,
        IReadOnlyCollection<string>? hiddenFields = null)
        => Forms.Validation.WorkflowFormCalculationEngine.ApplyCalculations(json, data, hiddenFields);

    /// <summary>
    /// 声明式联动服务端兜底（只认声明式条目，不执行任何函数）：
    /// 按控制字段当前值求值——缺省/display 条目条件不满足即剥离目标字段（hidden 优先于 required），
    /// required 匹配时返回追加必填，disabled 匹配时用历史值覆盖目标字段。
    /// </summary>
    public static ControlApplication ApplyDeclarativeControls(string? json,
        Dictionary<string, object?>? data, IReadOnlyDictionary<string, object?>? previous)
        => Forms.Validation.WorkflowFormControlRules.ApplyDeclarativeControls(json, data, previous);

    /// <summary>把流程变量中的 formData（JsonElement）转为可变字典，供权限处理后回写</summary>
    public static Dictionary<string, object?>? ToDataDictionary(object? formData)
        => Forms.Validation.WorkflowFormValueRules.ToDataDictionary(formData);

    /// <summary>按 parent.child 路径从数据字典取值（数据值可能是 JSON 元素或嵌套字典）</summary>
    public static bool TryGetValueByPath(IReadOnlyDictionary<string, object?>? data, string path, out object? value)
        => Forms.Validation.WorkflowFormValueRules.TryGetValueByPath(data, path, out value);

    internal static IReadOnlyList<WorkflowFieldDescriptor> BuildFieldDescriptors(string? json)
        => Forms.Validation.WorkflowFormFieldAccessor.BuildFieldDescriptors(json);

    internal static IReadOnlyList<WorkflowFieldDescriptor> BuildFieldDescriptors(JsonElement rule)
        => Forms.Validation.WorkflowFormFieldAccessor.BuildFieldDescriptors(rule);

    internal static void ValidateFieldDescriptors(JsonElement rule)
        => Forms.Validation.WorkflowFormFieldAccessor.ValidateFieldDescriptors(rule);

    /// <summary>ossId 兼容数字与数字字符串（历史值回填可能是字符串）</summary>
    internal static bool TryReadOssId(object? value, out long ossId)
        => Forms.Validation.WorkflowFormDataValidator.TryReadOssId(value, out ossId);
}
