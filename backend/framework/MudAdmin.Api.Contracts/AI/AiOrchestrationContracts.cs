using System.Text.Json;
using System.Text.Json.Serialization;

namespace MudAdmin.Api.Contracts.AI;

/// <summary>
/// 编排模式：<c>config</c> 为单 Agent 配置式（现状），
/// <c>graph</c> 为声明式 DAG。与既有 <c>Mode</c>（single/hierarchical）语义隔离，不得互相复用或改名合并。
/// </summary>
public static class AiOrchestrationModes
{
    /// <summary>单 Agent 配置式：由模型工具循环自主决定步骤（现有实现）</summary>
    public const string Config = "config";

    /// <summary>声明式 DAG：由发布快照冻结的 <see cref="AiWorkflowDsl"/> 显式决定步骤</summary>
    public const string Graph = "graph";

    /// <summary>全部合法取值（校验与前端下拉共用同一清单）</summary>
    public static readonly IReadOnlyList<string> All = [Config, Graph];

    /// <summary>归一化外部输入：空白按缺省 <see cref="Config"/> 处理，未知值原样返回由调用方拒绝。</summary>
    public static string Normalize(string? mode)
        => string.IsNullOrWhiteSpace(mode) ? Config : mode.Trim();
}

/// <summary>Agent 节点普通工具范围口径；MCP 服务与子智能体独立声明并集挂载，不受此开关影响。</summary>
public static class AiNodeToolModes
{
    /// <summary>仅挂载 toolNames 指定的普通工具（缺省值，避免未声明时扩权为全量）。</summary>
    public const string Whitelist = "whitelist";

    /// <summary>挂载当前用户可见的全部普通工具（写工具仍受 allowWriteTools 过滤）。</summary>
    public const string All = "all";

    /// <summary>归一外部取值：非 all 一律按 whitelist。</summary>
    public static string Normalize(string? mode)
        => string.Equals(mode, All, StringComparison.Ordinal) ? All : Whitelist;
}

/// <summary>组件节点类型稳定码；新增类型必须同步后端 <c>IAiNodeComponentRegistry</c> 与前端调色板（经描述符下发）。</summary>
public static class AiNodeTypes
{
    /// <summary>入口：注入 query / 附件 / 用户上下文</summary>
    public const string Begin = "Begin";

    /// <summary>单次模型调用（可选结构化输出）</summary>
    public const string Llm = "LLM";

    /// <summary>多轮 ReAct 智能体（工具/子智能体/MCP）</summary>
    public const string Agent = "Agent";

    /// <summary>知识检索（复用混合检索管线）</summary>
    public const string Retrieval = "Retrieval";

    /// <summary>单工具直调（经统一授权/护栏/提案）</summary>
    public const string Tool = "Tool";

    /// <summary>代码执行（沙箱内运行 Python/JavaScript，默认关闭）</summary>
    public const string Code = "Code";

    /// <summary>条件分支门（表达式求值）</summary>
    public const string Condition = "Condition";

    /// <summary>等值分支门（输入与出边字面值比对，首个命中互斥）</summary>
    public const string Switch = "Switch";

    /// <summary>关键字分类门（文本包含关键字即命中，按出边顺序互斥）</summary>
    public const string Categorize = "Categorize";

    /// <summary>评分分档门（分数落入数值区间即命中，按出边顺序互斥）</summary>
    public const string Scored = "Scored";

    /// <summary>循环子图宏：子节点按 parentId 折叠，有界迭代后可收敛部分结果</summary>
    public const string Loop = "Loop";

    /// <summary>并行子图宏：按数组逐项执行子图，限流且输出顺序对应输入顺序</summary>
    public const string Parallel = "Parallel";

    /// <summary>全局变量赋值</summary>
    public const string Variable = "Variable";

    /// <summary>消息渲染（模板 + 流式延迟渲染）</summary>
    public const string Message = "Message";

    /// <summary>人工填表挂起</summary>
    public const string UserFillUp = "UserFillUp";

    /// <summary>人工审批挂起</summary>
    public const string Approval = "Approval";
}

/// <summary>边语义：拓扑只有 <c>nodes</c> + <c>edges</c> 两份唯一事实，边必须显式声明语义。</summary>
public static class AiEdgeKinds
{
    /// <summary>顺序边：只表达执行次序，不携带数据</summary>
    public const string Sequential = "sequential";

    /// <summary>分支边：由上游分支门的 <c>_next</c> 或条件表达式决定命中</summary>
    public const string Branch = "branch";

    /// <summary>扇出边：并发执行全部后继</summary>
    public const string FanOut = "fan_out";

    /// <summary>扇入边：屏障语义，等待全部上游完成后汇合（必须配对）</summary>
    public const string FanIn = "fan_in";

    /// <summary>全部合法取值</summary>
    public static readonly IReadOnlyList<string> All = [Sequential, Branch, FanOut, FanIn];
}

/// <summary>编排运行状态（交互与自动运行共用 <c>sys_ai_workflow_run</c>）。</summary>
public static class AiWorkflowRunStatuses
{
    public const string Pending = "Pending";
    public const string Running = "Running";

    /// <summary>已挂起等待人工填表/审批：不持有执行线程与租约</summary>
    public const string WaitingForUser = "WaitingForUser";
    public const string Succeeded = "Succeeded";
    public const string Failed = "Failed";

    /// <summary>部分成功但预算越限或节点降级：保留已完成节点输出，需人工确认</summary>
    public const string NeedsAttention = "NeedsAttention";
    public const string Cancelled = "Cancelled";

    /// <summary>全部合法取值</summary>
    public static readonly IReadOnlyList<string> All =
    [
        Pending, Running, WaitingForUser, Succeeded, Failed, NeedsAttention, Cancelled
    ];
}

/// <summary>
/// 编排运行来源：<c>chat</c> 交互对话（经 <c>AiChatTurnService</c> 分流），
/// <c>automation</c> 自动运行（只承载 chat 常量先于 Job 落定为契约）。
/// </summary>
public static class AiWorkflowRunSources
{
    public const string Chat = "chat";
    public const string Automation = "automation";
}

/// <summary>append-only 执行事件类型（仅收录编排域细粒度控制事件）。</summary>
public static class AiExecutionEventTypes
{
    public const string NodeStarted = "node_started";
    public const string NodeFinished = "node_finished";
    public const string ToolInvoke = "tool_invoke";
    public const string ToolResult = "tool_result";
    public const string ModelCall = "model_call";
    public const string ProposalConfirmed = "proposal_confirmed";
    public const string Checkpoint = "checkpoint";
    public const string Interrupt = "interrupt";
    public const string Approval = "approval";
    public const string BranchMatched = "branch_matched";
    public const string VariableAssigned = "variable_assigned";
    public const string NodeRetry = "node_retry";
    public const string NodeForked = "node_forked";
    public const string RunCancelled = "run_cancelled";
    public const string Error = "error";
}

/// <summary>
/// 编排图 DSL。<paramref name="Layout"/> 只服务画布展示，随草稿保存但不进入语义哈希与编译产物。
/// 节点参数为可扩展 JSON，由组件描述符 <c>paramSchema</c> 校验，不做封闭强类型。
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiWorkflowDsl(
    int SchemaVersion,
    IReadOnlyList<AiWorkflowNode> Nodes,
    IReadOnlyList<AiWorkflowEdge> Edges,
    IReadOnlyDictionary<string, AiWorkflowVariable>? Variables = null,
    IReadOnlyDictionary<string, AiWorkflowLayoutItem>? Layout = null)
{
    /// <summary>当前支持的 DSL 版本；编译器升级时递增并保留旧版兼容窗口（未发布期可直接收敛到单一版本）。</summary>
    public const int SupportedSchemaVersion = 1;
}

/// <summary>
/// 图节点：<paramref name="NodeId"/> 唯一标识节点实例，允许同类型组件多实例。
/// <paramref name="ParentId"/> 非空表示该节点是 Loop/Parallel 子图宏的成员（宏作用域内唯一归属）。
/// </summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiWorkflowNode(
    string NodeId,
    string Type,
    string Name,
    JsonElement? Params = null,
    string? DisplayName = null,
    string? ParentId = null);

/// <summary>图边：<paramref name="DataFrom"/> 指向唯一上游节点时才携带数据；否则仅表达执行次序。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiWorkflowEdge(
    string From,
    string To,
    string Kind,
    string? Condition = null,
    string? DataFrom = null);

/// <summary>全局变量声明：<paramref name="Type"/> 取 string/number/boolean/json，缺省 string。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiWorkflowVariable(string Type = "string", JsonElement? Value = null);

/// <summary>画布坐标（仅展示，不参与语义哈希）。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AiWorkflowLayoutItem(int X = 0, int Y = 0);

/// <summary>
/// 组件描述符：前端调色板、参数表单与后端编译参数校验的单一事实来源；
/// <paramref name="Summary"/> 是不超过 8 字的常显语义副标题，调色板组件名下方灰显。
/// </summary>
public sealed record AiNodeComponentDescriptor(
    string Type,
    string DisplayName,
    string Category,
    string Summary,
    string Description,
    JsonElement ParamSchema,
    IReadOnlyList<string> RequiredCapabilities,
    bool SupportsStreaming,
    string OutputContract);

/// <summary>编译问题定位：节点 id + 字段（前端按该二元组回显，后端为唯一权威）。</summary>
public sealed record AiOrchestrationCompileIssue(string NodeId, string Field, string Code, string Message);

/// <summary>编排编译请求（保存/发布校验与前端即时镜像共用）。</summary>
public sealed record AiOrchestrationCompileRequest(AiWorkflowDsl Dsl);

/// <summary>编排编译结果：<paramref name="SemanticHash"/> 覆盖 schemaVersion/节点/边/参数/变量，排除布局。</summary>
public sealed record AiOrchestrationCompileResult(
    bool Success,
    IReadOnlyList<AiOrchestrationCompileIssue> Issues,
    string? SemanticHash,
    int SchemaVersion,
    string CompilerVersion);

/// <summary>运行摘要（列表/详情/时间线共用）。</summary>
public sealed record AiWorkflowRunSummary(
    long RunId,
    string RunKey,
    string Source,
    long AgentId,
    long AgentVersionId,
    string OrchestrationMode,
    string Status,
    string? CurrentNodeId,
    int UsedNodes,
    int BudgetNodes,
    int UsedTokens,
    int BudgetTokens,
    DateTime StartedAt,
    DateTime? FinishedAt,
    string? ErrorCode,
    long? ForkedFromCheckpointId = null);

/// <summary>
/// 编排运行运维筛选条件（GET /ai/orchestration/runs/ops/page）：全部可选；
/// 时间区间为半开 [BeginUtc, EndExclusiveUtc)，按运行触发时刻（create_time）过滤。
/// </summary>
public sealed record AiWorkflowRunOpsFilter(
    string? Source = null,
    string? Status = null,
    long? AgentId = null,
    long? JobId = null,
    DateTime? BeginUtc = null,
    DateTime? EndExclusiveUtc = null,
    int PageNum = 1,
    int PageSize = 20);

/// <summary>编排运行运维列表项：图运行全量视图（交互与自动来源统一展示）。</summary>
public sealed record AiWorkflowRunOpsItem(
    long RunId,
    string RunKey,
    string Source,
    long AgentId,
    long AgentVersionId,
    string OrchestrationMode,
    string Status,
    string? CurrentNodeId,
    int UsedNodes,
    int BudgetNodes,
    int UsedTokens,
    int BudgetTokens,
    long? JobId,
    string? SessionId,
    string? ErrorCode,
    string? ErrorMessage,
    DateTime? StartedAt,
    DateTime? FinishedAt,
    DateTime? CreateTime,
    long? ForkedFromCheckpointId);

/// <summary>挂起快照：断线重连按 runId 拉取后重渲染待办卡片，禁止依赖本地内存态。</summary>
public sealed record AiOrchestrationPendingSnapshot(
    long RunId,
    string RunKey,
    string NodeId,
    string NodeType,
    string ActionKind,
    string? FormSchemaJson,
    AiPendingAction? PendingAction,
    IReadOnlyList<string> RequiredFields);

/// <summary>恢复提交：注入用户填写内容或审批结论，按幂等键推进一次。</summary>
public sealed record AiOrchestrationResumeRequest(string RunKey, JsonElement Payload);

/// <summary>恢复结果：<paramref name="Advanced"/> 为 false 表示 CAS/租约未获取到执行权（并发重复提交）。</summary>
public sealed record AiOrchestrationResumeResult(bool Advanced, long RunId, string Status, string? ErrorCode = null);

/// <summary>
/// 叫停结果：<paramref name="Cancelled"/> 为 true 表示 CAS 将 Running/WaitingForUser 迁移到 Cancelled；
/// 为 false 表示当前状态已不可取消（Pending/终态），原样返回 status 不报错。
/// </summary>
public sealed record AiOrchestrationCancelResult(
    bool Cancelled,
    long RunId,
    string Status,
    string? ErrorCode = null);

/// <summary>
/// 已装配的 graph 运行上下文：由 <c>MudAdmin.AI</c> 在分流点一次性解析
/// （发布快照 + 会话历史 + 附件引用 + 节点端口），模块不得二次查询会话存储或智能体存储。
/// <para>
/// <paramref name="ModelKey"/> 为解析出的默认模型键，节点级覆盖仍以节点参数为准；
/// <paramref name="Variables"/> 非空时作为初始全局变量种子（评测按轨迹初始值复现），
/// 此时 DSL 声明的默认值不再注入，避免覆盖被测输入。
/// </para>
/// </summary>
public sealed record AiOrchestrationPreparedRun(
    long AgentId,
    long AgentVersionId,
    string SessionId,
    AiWorkflowDsl Workflow,
    string ModelKey,
    IReadOnlyList<AiChatHistoryMessage> History,
    IReadOnlyList<AiNodeAttachmentRef>? Attachments,
    AiAgentKnowledgeConfig KnowledgeConfig,
    AiNodePorts Ports,
    string Query,
    long UserId,
    string? UserName,
    string Source,
    IReadOnlyDictionary<string, JsonElement>? Variables = null);

/// <summary>
/// 恢复装配绑定：模块从 <c>sys_ai_workflow_run</c> + 最近检查点画布合成，
/// 交 AI 层重建端口/历史/知识配置；DSL 三元组校验仍由模块执行。
/// </summary>
public sealed record AiOrchestrationRunBinding(
    long AgentId,
    long AgentVersionId,
    string? SessionId,
    long UserId,
    string? UserName,
    string Query,
    IReadOnlyList<AiNodeAttachmentRef>? Attachments,
    string Source);

/// <summary>
/// 编排运行上下文装配端口：由 <c>MudAdmin.AI</c> 实现并注册，
/// <c>modules/AiOrchestration</c> 只依赖接口——首次分流与挂起续跑共用同一装配口径。
/// </summary>
public interface IAiOrchestrationRunContextProvider
{
    /// <summary>
    /// 首次分流装配：校验请求、解析发布快照；<c>OrchestrationMode != graph</c> 或总闸关闭返回 null，
    /// 由既有对话引擎继续处理（分流读快照字段，不二次查询）。
    /// </summary>
    Task<AiOrchestrationPreparedRun?> PrepareAsync(AiChatRequest request, CancellationToken ct = default);

    /// <summary>按运行绑定重建上下文（用于挂起续跑）；装配失败抛异常，禁止静默回落。</summary>
    Task<AiOrchestrationPreparedRun> PrepareResumeAsync(
        AiOrchestrationRunBinding binding, CancellationToken ct = default);
}

/// <summary>内置智能体模板（Seeding 声明，模板与用户草稿解耦）。</summary>
public sealed record AiAgentTemplateDto(
    string TemplateKey,
    string Name,
    string CanvasCategory,
    string Description,
    string OrchestrationMode,
    AiWorkflowDsl? Workflow,
    bool IsDemo = false);

/// <summary>
/// 「从模板创建」套用请求：只覆盖资产展示字段与知识库选择。
/// 编排 DSL 始终取自模板；<paramref name="KnowledgeIds"/> 非空时替换 Retrieval 节点参数中的占位知识库 ID，
/// 并作为草稿的知识引用入参；服务端不直接落库，返回既有 <c>POST ai/agent/draft</c> 的预填载荷。
/// </summary>
public sealed record AiAgentTemplateApplyRequest(
    string? AgentKey = null,
    string? Name = null,
    string? Description = null,
    IReadOnlyList<long>? KnowledgeIds = null);

/// <summary>配置→初始图投影的未映射项：字段、原因与建议动作；界面必须显式展示，不得静默丢弃。</summary>
public sealed record AiWorkflowProjectionWarning(string Field, string Message, string? Suggestion = null);

/// <summary>配置→初始图投影结果：可编译的初始 DSL 与未映射项清单（由后端唯一实现生成）。</summary>
public sealed record AiWorkflowProjectionResult(
    AiWorkflowDsl Workflow,
    IReadOnlyList<AiWorkflowProjectionWarning> Warnings);
