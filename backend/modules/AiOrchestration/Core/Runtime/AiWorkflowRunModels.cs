using System.Text.Json;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Compile;

namespace MudAdmin.Modules.AiOrchestration.Runtime;

/// <summary>
/// 运行期错误码：与编译期 <see cref="AiWorkflowCompileCodes"/> 分离，供时间线/SSE 分流；
/// 预算越限类错误按 收敛为 <c>NeedsAttention</c>，其余失败按 <c>Failed</c>。
/// </summary>
public static class AiOrchestrationRunCodes
{
    /// <summary>节点执行抛出未分类异常。</summary>
    public const string NodeFailed = "NODE_FAILED";

    /// <summary>分支门零命中且未声明默认边。</summary>
    public const string ConditionNoMatch = "CONDITION_NO_MATCH";

    /// <summary>单节点墙钟超时。</summary>
    public const string NodeTimeout = "NODE_TIMEOUT";

    /// <summary>单次运行节点数越限。</summary>
    public const string MaxNodesExceeded = "MAX_NODES_EXCEEDED";

    /// <summary>单次运行 token 预算越限。</summary>
    public const string TokenBudgetExceeded = "TOKEN_BUDGET_EXCEEDED";

    /// <summary>整场运行墙钟预算越限。</summary>
    public const string WallClockExceeded = "WALL_CLOCK_EXCEEDED";

    /// <summary>节点类型没有可用处理器（组件已下线但快照仍引用）。</summary>
    public const string NodeHandlerMissing = "NODE_HANDLER_MISSING";

    /// <summary>外部请求取消。</summary>
    public const string ExecutionCancelled = "EXECUTION_CANCELLED";

    /// <summary>拓扑可达终态但调度未产出终态输出（异常图或全部路径被跳过）。</summary>
    public const string NoTerminalReached = "NO_TERMINAL_REACHED";

    /// <summary>Loop/Parallel 的 itemsTemplate 渲染结果不是 JSON 数组（或无法渲染）。</summary>
    public const string MacroItemsInvalid = "MACRO_ITEMS_INVALID";

    /// <summary>Loop 达到 maxIterations 上限被截断：保留部分结果并收敛 NeedsAttention（不抛错）。</summary>
    public const string LoopMaxIterations = "LOOP_MAX_ITERATIONS";

    /// <summary>条件表达式运行时求值失败（编译期已通过，运行期出现即视为节点失败）。</summary>
    public const string ConditionEvalFailed = "CONDITION_EVAL_FAILED";

    /// <summary>人工挂起动作类型：工具写动作提案。</summary>
    public const string ToolApprovalAction = "tool_approval";

    /// <summary>人工挂起动作类型：填表补全。</summary>
    public const string UserFillUpAction = "user_fillup";

    /// <summary>人工挂起动作类型：审批。</summary>
    public const string ApprovalAction = "approval";

    /// <summary>恢复提交的用户输入未通过节点声明的必填校验。</summary>
    public const string UserInputInvalid = "USER_INPUT_INVALID";

    /// <summary>续跑指定的节点不在当前编译图（检查点与图三元组本应已拦截，兜底）。</summary>
    public const string ResumeNodeMissing = "RESUME_NODE_MISSING";

    /// <summary>结构化输出经有界修复重试后仍不符合 schema。</summary>
    public const string StructuredOutputInvalid = "STRUCTURED_OUTPUT_INVALID";

    /// <summary>运行租约过期被后台回收（执行端失联）。</summary>
    public const string LeaseExpired = "LEASE_EXPIRED";

    /// <summary>录制回放缺失或记录已截断（不回落真实调用）。</summary>
    public const string ReplayRecordMissing = AiReplayRecordMissingException.ErrorCodeValue;

    /// <summary>预算越限类错误码：这些错误保留已完成节点输出并收敛为 NeedsAttention。</summary>
    public static readonly IReadOnlyList<string> AttentionCodes =
    [
        AiChatErrorCodes.QuotaExceeded, MaxNodesExceeded, TokenBudgetExceeded, WallClockExceeded, LoopMaxIterations
    ];
}

/// <summary>
/// 节点执行的归一化产出：写入画布、累计用量；<paramref name="NextNodeId"/> 仅由分支门填写。
/// </summary>
public sealed record AiNodeExecutionData(
    string Content,
    string? ModelKey = null,
    int InputTokens = 0,
    int OutputTokens = 0,
    IReadOnlyList<AiChatCitation>? Citations = null,
    AiPendingAction? PendingAction = null,
    IReadOnlyList<AiToolCallTrace>? ToolCalls = null,
    bool Terminal = false,
    string? NextNodeId = null,
    bool BudgetExceeded = false,
    AiNodeSuspend? Suspend = null,
    /// <summary>本节点写入的全局变量赋值（Variable 节点事件溯源用；其余节点为空）。</summary>
    IReadOnlyList<AiVariableAssignment>? Assignments = null);

/// <summary>变量赋值项：渲染后的值按声明类型归一化后落全局变量表。</summary>
public sealed record AiVariableAssignment(string Name, JsonElement Value);

/// <summary>
/// 图级挂起信息：写动作提案、人工填表与审批共用同一形状，
/// 由检查点保存并在恢复时重渲染待办卡片。
/// </summary>
public sealed record AiNodeSuspend(
    long RunId,
    string RunKey,
    string NodeId,
    string NodeType,
    string ActionKind,
    string? FormSchemaJson,
    AiPendingAction? PendingAction,
    IReadOnlyList<string> RequiredFields,
    string Summary)
{
    /// <summary>
    /// 挂起明细 → 待办卡片动作：保留提案明细（Id/Title/Format/DetailsJson/ToolKey），
    /// 仅补齐图运行定位字段与人工填表专属字段；无提案明细时按挂起自带信息兜底。
    /// </summary>
    internal AiPendingAction ToStreamPendingAction() => PendingAction is { } action
        ? action with { RunId = RunId, NodeId = NodeId, FormSchemaJson = FormSchemaJson, RequiredFields = RequiredFields }
        : new(RunId, NodeType, ActionKind, Summary, ActionKind,
            RunId: RunId, NodeId: NodeId, FormSchemaJson: FormSchemaJson, RequiredFields: RequiredFields);
}

/// <summary>
/// 一次图运行的输入：运行标识 + 会话历史 + 预算。历史与知识配置由调用方装配，
/// 引擎不自行读取会话存储，保持纯函数式可测试。
/// </summary>
public sealed record AiWorkflowRunRequest(
    long RunId,
    string RunKey,
    string Source,
    long AgentId,
    long AgentVersionId,
    string? SessionId,
    long UserId,
    string? UserName,
    string Query,
    IReadOnlyList<AiNodeAttachmentRef>? Attachments,
    IReadOnlyList<AiChatHistoryMessage> History,
    AiAgentKnowledgeConfig KnowledgeConfig,
    int BudgetNodes,
    int BudgetTokens,
    int BudgetWallClockSeconds = 0);

/// <summary>运行上下文：在节点间共享的不可变事实（节点执行时只读引用）。</summary>
public sealed record AiWorkflowRunContext(
    long RunId,
    string RunKey,
    string Source,
    long AgentId,
    long AgentVersionId,
    string? SessionId,
    long UserId,
    string? UserName,
    string Query,
    IReadOnlyList<AiNodeAttachmentRef>? Attachments,
    IReadOnlyList<AiChatHistoryMessage> History,
    AiAgentKnowledgeConfig KnowledgeConfig,
    AiNodePorts Ports,
    TimeProvider Clock)
{
    /// <summary>
    /// 展示型流观察者（仅交互 SSE 运行非空；离线评测/自动运行为 null）。
    /// 处理器据此把模型增量帧转发到前端（延迟流式），不参与持久化。
    /// </summary>
    public IAiRunObserver? Observer { get; set; }

    /// <summary>
    /// 续跑恢复的挂起明细：仅续跑运行非空，调度器在清除画布待办前捕获，
    /// 供被挂起节点在恢复执行时读取提案主键等明细（画布上的 PendingSuspend 已清空）。
    /// </summary>
    public AiNodeSuspend? ResumeSuspend { get; set; }

    /// <summary>本场运行启动时刻（与调度器 _clock 同源）：用于节点/退避剩余墙钟计算。</summary>
    public DateTimeOffset StartedAt { get; init; }
}

/// <summary>节点重试通知：由调度器在退避前发出，供持久化观察者写 node_retry 事件。</summary>
public sealed record AiNodeRetryNotice(
    long RunId,
    string NodeId,
    string NodeType,
    int Attempt,
    string ErrorCode,
    int DelayMs);

/// <summary>
/// 图运行结果：状态取 <see cref="AiWorkflowRunStatuses"/>；<paramref name="Canvas"/> 即最近检查点内容，
/// 由调用方持久化；<paramref name="Suspend"/> 非空表示已挂起等待人工输入。
/// </summary>
public sealed record AiWorkflowRunResult(
    string Status,
    AiCanvasState Canvas,
    AiNodeSuspend? Suspend,
    string? ErrorCode,
    TimeSpan Duration,
    /// <summary>最近一次已落库检查点主键；挂起时供编排层回填运行记录。</summary>
    long LastCheckpointId = 0)
{
    /// <summary>是否成功完成（允许存在非预算类失败明细时为 false）。</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Succeeded => Status == AiWorkflowRunStatuses.Succeeded;
}

/// <summary>
/// 检查点写入上下文：调度器在节点完整成功后构造；<paramref name="Canvas"/> 即待序列化的业务态快照，
/// 三元组用于恢复校验。
/// </summary>
public sealed record AiRunCheckpoint(
    long RunId,
    string NodeId,
    int Cursor,
    AiCanvasState Canvas,
    string DslHash,
    int WorkflowSchemaVersion,
    string CompilerVersion,
    /// <summary>落库后的检查点主键（调度器写入后回填，供挂起收口登记）。</summary>
    long Id = 0);

/// <summary>
/// 恢复续跑入参：从检查点还原画布并把用户提交载荷注入被挂起节点重跑一次。
/// <paramref name="NodeId"/> 必须与最近检查点的节点一致；<paramref name="Canvas"/> 为该检查点快照。
/// </summary>
public sealed record AiWorkflowRunResume(string NodeId, JsonElement Payload, AiCanvasState Canvas);

/// <summary>
/// 异步观察者：调度器在节点边界回调，用于检查点/事件落库与 SSE。
/// 实现方须自行保证幂等；持久化型观察者（检查点/事件）抛错视为本次运行失败并上抛收敛，
/// 而展示型观察者（SSE 转发）应自行吞掉发送异常，避免通道故障放大为业务失败。
/// </summary>
public interface IAiRunObserver
{
    /// <summary>
    /// 是否消费节点增量帧：仅展示型观察者（SSE）为 true；持久化型/离线为 false，
    /// 调度器据此判定是否启用延迟流式，避免非交互链路误走流式端口。
    /// </summary>
    bool AcceptsStreaming => false;

    /// <summary>节点开始执行。</summary>
    ValueTask NodeStartedAsync(AiCompiledNode node, CancellationToken ct = default);

    /// <summary>节点完整成功（含副作用提交）；<paramref name="cursor"/> 为编译顺序游标。</summary>
    ValueTask NodeFinishedAsync(AiCompiledNode node, AiNodeExecutionData data, int cursor, CancellationToken ct = default);

    /// <summary>
    /// 节点增量帧（延迟流式）：仅当调度器判定该节点符合「唯一直接下游均为 Message 终止节点」时转发。
    /// 默认空实现：非展示型观察者（事件落库/离线评测）无需感知增量，避免破坏既有实现。
    /// </summary>
    ValueTask NodeStreamingAsync(AiCompiledNode node, AiNodeStreamFrame frame, CancellationToken ct = default) => ValueTask.CompletedTask;

    /// <summary>节点失败：<paramref name="failFast"/> 为 true 表示本次运行随即终止。</summary>
    ValueTask NodeFailedAsync(AiCompiledNode node, string code, string message, bool failFast, CancellationToken ct = default);

    /// <summary>节点失败后即将重试：默认空实现，既有 fake/展示型观察者无需实现。</summary>
    ValueTask NodeRetryAsync(AiNodeRetryNotice notice, CancellationToken ct = default) => ValueTask.CompletedTask;

    /// <summary>分支门命中或未命中某条出边（<paramref name="nextNodeId"/> 为命中的后继）。</summary>
    ValueTask BranchMatchedAsync(AiCompiledNode node, string? nextNodeId, string? condition,
        CancellationToken ct = default);

    /// <summary>变量赋值完成。</summary>
    ValueTask VariablesAssignedAsync(AiCompiledNode node, IReadOnlyList<AiVariableAssignment> assignments, CancellationToken ct = default);

    /// <summary>
    /// 节点完整成功后的检查点写入，返回已持久化的检查点主键，供挂起时回填运行记录。
    /// </summary>
    ValueTask<long> CheckpointWrittenAsync(AiRunCheckpoint checkpoint, CancellationToken ct = default);

    /// <summary>运行挂起等待人工输入；调度器保证检查点先于本回调落库。</summary>
    ValueTask SuspendedAsync(AiNodeSuspend suspend, AiRunCheckpoint checkpoint, CancellationToken ct = default);

    /// <summary>运行级错误（预算/拓扑收敛等非节点失败）。</summary>
    ValueTask FaultedAsync(string code, string message, CancellationToken ct = default);

    /// <summary>
    /// 外部叫停收口（DB 已 Cancelled）：默认空实现，既有 fake/展示型观察者无需实现；
    /// 持久化型写 run_cancelled 事件，展示型下发 phase 帧。客户端断连不触发本回调。
    /// </summary>
    ValueTask RunCancelledAsync(string errorCode, CancellationToken ct = default) => ValueTask.CompletedTask;
}
