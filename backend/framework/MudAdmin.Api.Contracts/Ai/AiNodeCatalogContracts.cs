using System.Text.Json;

namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 组件描述符注册表：前端调色板、参数表单与后端编译参数校验的单一事实来源。
/// 实现位于 <c>MudAdmin.Modules.AiOrchestration</c>，经 DI 装配；<c>GET /ai/orchestration/components</c> 下发同一份清单，
/// 前端不得持有组件 schema 副本。
/// </summary>
public interface IAiNodeComponentRegistry
{
    /// <summary>按类型取描述符；未知类型返回 null（编译器据此拒绝）。</summary>
    AiNodeComponentDescriptor? Find(string type);

    /// <summary>全部描述符（按 category + displayName 稳定排序，供调色板分组展示）。</summary>
    IReadOnlyList<AiNodeComponentDescriptor> List();
}

/// <summary>编译问题码（PascalCase 常量；前端按 code 分流文案，禁止解析中文）。</summary>
public static class AiWorkflowCompileCodes
{
    /// <summary>DSL 顶层字段缺失/非法</summary>
    public const string DslInvalid = "DSL_INVALID";

    /// <summary>schemaVersion 不受支持</summary>
    public const string SchemaVersionUnsupported = "SCHEMA_VERSION_UNSUPPORTED";

    /// <summary>节点缺少 nodeId</summary>
    public const string NodeIdMissing = "NODE_ID_MISSING";

    /// <summary>nodeId 重复</summary>
    public const string NodeIdDuplicate = "NODE_ID_DUPLICATE";

    /// <summary>nodeId 格式非法（必须为字母/下划线开头的 1~64 位标识）</summary>
    public const string NodeIdMalformed = "NODE_ID_MALFORMED";

    /// <summary>节点名称为空</summary>
    public const string NodeNameMissing = "NODE_NAME_MISSING";

    /// <summary>未知节点类型</summary>
    public const string NodeTypeUnknown = "NODE_TYPE_UNKNOWN";

    /// <summary>代码节点存在但沙箱总闸未启用（Ai:Sandbox:Enabled=false）</summary>
    public const string SandboxDisabled = "SANDBOX_DISABLED";

    /// <summary>编排引擎总闸未启用（Ai:Orchestration:Enabled=false）</summary>
    public const string OrchestrationDisabled = "ORCHESTRATION_DISABLED";

    /// <summary>节点参数不是 JSON 对象</summary>
    public const string NodeParamsNotObject = "NODE_PARAMS_NOT_OBJECT";

    /// <summary>缺少必填参数</summary>
    public const string NodeParamRequired = "NODE_PARAM_REQUIRED";

    /// <summary>存在未声明参数（paramSchema additionalProperties=false）</summary>
    public const string NodeParamUnknown = "NODE_PARAM_UNKNOWN";

    /// <summary>参数类型不匹配</summary>
    public const string NodeParamType = "NODE_PARAM_TYPE";

    /// <summary>参数取值越界（enum/minimum/maximum/minLength/maxLength）</summary>
    public const string NodeParamRange = "NODE_PARAM_RANGE";

    /// <summary>边语义未知</summary>
    public const string EdgeKindUnknown = "EDGE_KIND_UNKNOWN";

    /// <summary>边引用了不存在的节点</summary>
    public const string EdgeNodeMissing = "EDGE_NODE_MISSING";

    /// <summary>自环边（Loop 宏之外的直接自环一律拒绝）</summary>
    public const string EdgeSelfLoop = "EDGE_SELF_LOOP";

    /// <summary>重复边（同起点/终点/语义）</summary>
    public const string EdgeDuplicate = "EDGE_DUPLICATE";

    /// <summary>条件表达式为空但边声明为 branch</summary>
    public const string EdgeConditionMissing = "EDGE_CONDITION_MISSING";

    /// <summary>分支门没有出边或条件非法</summary>
    public const string BranchGateInvalid = "BRANCH_GATE_INVALID";

    /// <summary>分支门条件语法与该门类型不匹配</summary>
    public const string GateConditionSyntax = "GATE_CONDITION_SYNTAX";

    /// <summary>parentId 指向的节点不存在或不是子图宏</summary>
    public const string MacroParentUnknown = "MACRO_PARENT_UNKNOWN";

    /// <summary>子图作用域非法：跨作用域边、嵌套宏、入口/出口缺失、宏内 fan_out/fan_in 等</summary>
    public const string MacroScopeInvalid = "MACRO_SCOPE_INVALID";

    /// <summary>Loop 缺少终止条件（iterations/while/itemsTemplate 至少其一）</summary>
    public const string MacroTerminationMissing = "MACRO_TERMINATION_MISSING";

    /// <summary>Parallel 缺少数组来源 itemsTemplate</summary>
    public const string MacroItemsMissing = "MACRO_ITEMS_MISSING";

    /// <summary>存在环（仅允许 Loop/Parallel 子图内部的有界回路；顶层图与宏内静态环一律拒绝）</summary>
    public const string GraphCycle = "GRAPH_CYCLE";

    /// <summary>缺少唯一 Begin 节点</summary>
    public const string BeginMissing = "BEGIN_MISSING";

    /// <summary>Begin 节点存在入边</summary>
    public const string BeginHasIncoming = "BEGIN_HAS_INCOMING";

    /// <summary>存在不可达节点</summary>
    public const string NodeUnreachable = "NODE_UNREACHABLE";

    /// <summary>没有任何终态节点（无出边节点）</summary>
    public const string TerminalMissing = "TERMINAL_MISSING";

    /// <summary>终态节点仍有未定义后续（终态节点出现出边即为非法声明）</summary>
    public const string TerminalHasOutgoing = "TERMINAL_HAS_OUTGOING";

    /// <summary>fan_out 没有配对的 fan_in</summary>
    public const string FanOutUnpaired = "FAN_OUT_UNPAIRED";

    /// <summary>fan_in 没有对应的 fan_out 来源</summary>
    public const string FanInUnpaired = "FAN_IN_UNPAIRED";

    /// <summary>多上游输入规则缺失：多条 sequential 入边但无 dataFrom/inputMap</summary>
    public const string InputRuleMissing = "INPUT_RULE_MISSING";

    /// <summary>多个 dataFrom 冲突</summary>
    public const string DataFromConflict = "DATA_FROM_CONFLICT";

    /// <summary>dataFrom 指向的上游不在该节点入边集合中</summary>
    public const string DataFromUnknown = "DATA_FROM_UNKNOWN";

    /// <summary>变量声明类型未知</summary>
    public const string VariableTypeUnknown = "VARIABLE_TYPE_UNKNOWN";

    /// <summary>模板引用了未声明变量或未知函数</summary>
    public const string TemplateReferenceUnknown = "TEMPLATE_REFERENCE_UNKNOWN";

    /// <summary>条件表达式引用未知变量/函数</summary>
    public const string ConditionReferenceUnknown = "CONDITION_REFERENCE_UNKNOWN";

    /// <summary>条件表达式语法错误</summary>
    public const string ConditionSyntax = "CONDITION_SYNTAX";
}
