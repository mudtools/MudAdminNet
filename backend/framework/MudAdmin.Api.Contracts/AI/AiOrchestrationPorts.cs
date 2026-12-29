namespace MudAdmin.Api.Contracts.AI;

/// <summary>
/// 节点调用上下文：节点端口只承载「一次节点执行」的归一化请求/结果，
/// SSE 帧、会话落库、推荐追问与最终脱敏由编排收口（整轮语义不变量）。
/// </summary>
public sealed record AiNodeCallContext(
    long RunId,
    string RunKey,
    long AgentId,
    long AgentVersionId,
    string? SessionId,
    string NodeId,
    string NodeType,
    // chat=交互对话；automation=自动运行。决定写动作是否可自动确认
    string Source);

/// <summary>节点消息（role 仅 user/assistant/system；附件经服务端装载，节点只传引用）。</summary>
public sealed record AiNodeChatMessage(string Role, string Content, IReadOnlyList<AiNodeAttachmentRef>? Attachments = null);

/// <summary>节点附件引用：<c>OssId</c> 超过 JS 安全整数时前端按字符串传入，服务端按归属读取字节。</summary>
public sealed record AiNodeAttachmentRef(
    string Kind,
    [property: System.Text.Json.Serialization.JsonNumberHandling(
        System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString)] long OssId);

/// <summary>结构化输出声明：<paramref name="SchemaJson"/> 为 JSON Schema 文本；为空表示自由文本。</summary>
public sealed record AiNodeStructuredOutput(string SchemaJson);

/// <summary>单次模型调用请求（非流式与流式共用同一声明）。</summary>
public sealed record AiNodeModelRequest(
    AiNodeCallContext Call,
    string ModelKey,
    string SystemInstruction,
    IReadOnlyList<AiNodeChatMessage> Messages,
    AiAgentModelParameters? Parameters,
    AiNodeStructuredOutput? StructuredOutput,
    int MaxOutputTokens);

/// <summary>模型归一化结果：MAF 类型不外泄，用量口径与对话链路一致。</summary>
public sealed record AiNodeModelResult(
    string Content,
    string? ReasoningContent,
    int InputTokens,
    int OutputTokens,
    string? ModelKey,
    string? DegradedFrom,
    bool BudgetExceeded);

/// <summary>模型流式帧：与对话链路的 phase/text/reasoning/usage 语义对齐，由编排映射为 SSE 帧。</summary>
public sealed record AiNodeStreamFrame(
    string Delta,
    string? ReasoningDelta = null,
    bool Done = false,
    AiNodeUsage? Usage = null);

/// <summary>节点用量快照（done 帧携带）。</summary>
public sealed record AiNodeUsage(int InputTokens, int OutputTokens);

/// <summary>
/// 节点级模型端口：实现位于 <c>MudAdmin.AI</c>，
/// 内部复用 <c>AiAgentFactory</c>/<c>AiModelTurnRunner</c>，不得递归进入整轮对话引擎。
/// </summary>
public interface IAiNodeModelInvoker
{
    /// <summary>非流式单次调用</summary>
    Task<AiNodeModelResult> InvokeAsync(AiNodeModelRequest request, CancellationToken ct = default);

    /// <summary>流式单次调用（工具调用/结果不在此层循环）</summary>
    IAsyncEnumerable<AiNodeStreamFrame> OpenStreamAsync(AiNodeModelRequest request, CancellationToken ct = default);
}

/// <summary>节点可用工具声明（只暴露函数名；授权/护栏/提案在工具端口内统一裁决）。</summary>
public sealed record AiNodeToolSpec(string Name, string DisplayName = "", string Description = "");

/// <summary>多轮 ReAct 智能体节点请求。</summary>
public sealed record AiNodeAgentRequest(
    AiNodeCallContext Call,
    string ModelKey,
    string SystemInstruction,
    IReadOnlyList<AiNodeChatMessage> Messages,
    IReadOnlyList<AiNodeToolSpec> Tools,
    AiAgentModelParameters? Parameters,
    int MaxTurns,
    bool AllowWriteTools,
    AiNodeStructuredOutput? StructuredOutput = null,
    string ToolMode = AiNodeToolModes.Whitelist,
    IReadOnlyList<long>? SubAgentIds = null,
    IReadOnlyList<long>? McpServerIds = null);

/// <summary>多轮智能体节点结果：<paramref name="PendingAction"/> 非空表示产生待确认写提案并使运行挂起。</summary>
public sealed record AiNodeAgentResult(
    string Content,
    string? ReasoningContent,
    int InputTokens,
    int OutputTokens,
    int ToolCalls,
    string? ModelKey,
    string? DegradedFrom,
    AiPendingAction? PendingAction,
    bool BudgetExceeded);

/// <summary>多轮智能体节点端口（每次节点执行新建独立 MAF 会话，不跨节点持久化）。</summary>
public interface IAiNodeAgentRunner
{
    Task<AiNodeAgentResult> RunAsync(AiNodeAgentRequest request, CancellationToken ct = default);

    IAsyncEnumerable<AiNodeStreamFrame> RunStreamAsync(AiNodeAgentRequest request, CancellationToken ct = default);
}

/// <summary>单工具直调请求：<paramref name="ArgumentsJson"/> 为工具入参 JSON 文本。</summary>
public sealed record AiToolInvokeRequest(AiNodeCallContext Call, string Name, string ArgumentsJson);

/// <summary>单工具直调结果：<paramref name="PendingAction"/> 非空表示该工具为写动作且需人工确认。</summary>
public sealed record AiToolInvokeResult(string Content, AiPendingAction? PendingAction = null);

/// <summary>节点工具端口：复用插件化工具源 + 授权 + 护栏 + 提案，不新增第二套预算体系。</summary>
public interface IAiToolInvoker
{
    Task<AiToolInvokeResult> InvokeAsync(AiToolInvokeRequest request, CancellationToken ct = default);

    /// <summary>
    /// 人工确认后按提案主键幂等执行已落库的写动作提案：
    /// 同一提案只执行业务动作一次，重复确认由提案表 CAS 拒绝；不得再次发起工具调用生成新提案。
    /// </summary>
    Task<AiToolInvokeResult> ConfirmAsync(long proposalId, AiNodeCallContext nodeCall,
        CancellationToken ct = default);
}

/// <summary>配额预扣凭证（实际服务模型 + 已预留输入 token；归还按同口径回退）。</summary>
public sealed record AiNodeQuotaLease(string LeaseId, string ModelKey, int ReservedInputTokens);

/// <summary>配额预扣请求：估算输入按tokenizer口径，未上报时按既有估算回退。</summary>
public sealed record AiNodeQuotaRequest(
    AiNodeCallContext Call,
    string ModelKey,
    int EstimatedInputTokens,
    int MaxOutputTokens);

/// <summary>节点配额快照（运行中成本可见性：已用/预算/剩余）。</summary>
public sealed record AiNodeQuotaSnapshot(int UsedTokens, int BudgetTokens, int RemainingTokens);

/// <summary>
/// 节点配额端口：一对一适配既有 <c>AiQuotaLedger</c> 的预扣/归还/结算三段式，
/// 禁止在节点端口内再建本地预扣账本。
/// </summary>
public interface IAiNodeQuotaPort
{
    /// <summary>预扣；预算不足返回 null（由执行器收敛为 NeedsAttention，不抛异常）</summary>
    Task<AiNodeQuotaLease?> ReserveAsync(AiNodeQuotaRequest request, CancellationToken ct = default);

    /// <summary>归还预留（未完成/失败时调用）</summary>
    Task ReleaseAsync(AiNodeQuotaLease lease, CancellationToken ct = default);

    /// <summary>按实际输出结算</summary>
    Task CommitAsync(AiNodeQuotaLease lease, int outputTokens, CancellationToken ct = default);

    /// <summary>读取本次运行已用/预算 token</summary>
    Task<AiNodeQuotaSnapshot> SnapshotAsync(AiNodeCallContext context, CancellationToken ct = default);
}

/// <summary>节点流式掩码会话（形状与 Application 层一致，由 AI 适配器桥接，避免模块反向引用应用层）。</summary>
public interface IAiNodeStreamingMask
{
    /// <summary>送入一个增量，返回其中可安全下发的部分（可能为空串）</summary>
    string Push(string delta);

    /// <summary>冲刷残余窗口（流结束时调用一次）</summary>
    string Flush();
}

/// <summary>节点内容脱敏端口：节点 I/O 进模型前与出用户前均须经过。</summary>
public interface IAiNodeContentMaskPort
{
    Task<string> MaskAsync(string content, CancellationToken ct = default);

    Task<IAiNodeStreamingMask> StartAsync(CancellationToken ct = default);
}

/// <summary>代码沙箱执行结果。</summary>
public sealed record AiCodeExecutionResult(
    string Stdout,
    string Stderr,
    int ExitCode,
    long ExecutionTimeMs,
    IReadOnlyList<string> Artifacts);

/// <summary>代码执行沙箱端口：provider 由配置选定，默认关闭时节点不可用。</summary>
public interface ICodeExecutionSandbox
{
    /// <summary>支持的语言清单（小写代码，如 python/javascript）</summary>
    IReadOnlyList<string> SupportedLanguages { get; }

    /// <summary>初始化执行环境（provider 相关资源准备）</summary>
    Task InitializeAsync(CancellationToken ct = default);

    /// <summary>执行一段代码（无出网、限定资源；超时由 provider 强制中断）</summary>
    Task<AiCodeExecutionResult> ExecuteCodeAsync(
        string language, string script, int timeoutSeconds, CancellationToken ct = default);

    /// <summary>销毁执行环境并释放资源</summary>
    Task DestroyAsync(CancellationToken ct = default);

    /// <summary>provider 健康检查</summary>
    Task<bool> HealthCheckAsync(CancellationToken ct = default);
}

/// <summary>Web 搜索命中项。</summary>
public sealed record AiWebSearchHit(string Title, string Url, string Snippet);

/// <summary>Web 搜索/抓取响应：<paramref name="Error"/> 非空表示上游不可用（出站策略拒绝同样落此）。</summary>
public sealed record AiWebSearchResponse(IReadOnlyList<AiWebSearchHit> Hits, string? Error = null);

/// <summary>Web 搜索端口：出站一律经 OutboundPolicyGuard，默认 Disabled。</summary>
public interface IAiWebSearchProvider
{
    Task<AiWebSearchResponse> SearchAsync(string query, int topN, CancellationToken ct = default);

    Task<AiWebSearchResponse> FetchAsync(string url, CancellationToken ct = default);
}

/// <summary>只读 SQL 查询结果（列名 + 行数据，全部字符串化避免精度丢失）。</summary>
public sealed record AiSqlQueryResult(
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyList<string>> Rows,
    long RowCount,
    string? Error = null);

/// <summary>只读 SQL 查询的结果上限：服务侧最多返回 <see cref="MaxRows"/> 行，工具侧据此提示截断。</summary>
public static class AiSqlQueryLimits
{
    public const int MaxRows = 500;
}

/// <summary>只读 Text2SQL 端口：仅允许 SELECT，连接与凭证由管理端数据源提供。</summary>
public interface IAiSqlQueryService
{
    Task<AiSqlQueryResult> QueryAsync(long dataSourceId, string sql, CancellationToken ct = default);
}

/// <summary>执行事件写入请求（append-only；逻辑时钟由存储分配）。</summary>
public sealed record AiExecutionEventWrite(
    long RunId,
    string EventType,
    string? NodeId,
    long? ParentEventId,
    string PayloadJson);

/// <summary>执行事件行（回放/时间线读取口径）。</summary>
public sealed record AiExecutionEventRow(
    long EventId,
    long Seq,
    long? ParentEventId,
    string EventType,
    string? NodeId,
    string PayloadJson,
    DateTime CreatedAt);

/// <summary>执行事件存储端口：默认关系库实现，预留可插拔。</summary>
public interface IExecutionEventStore
{
    /// <summary>追加一条事件，返回事件 ID（逻辑时钟 seq 由实现分配）</summary>
    Task<long> AppendAsync(AiExecutionEventWrite write, CancellationToken ct = default);

    /// <summary>按运行读取全部事件（按 seq 升序）</summary>
    Task<IReadOnlyList<AiExecutionEventRow>> ListByRunAsync(long runId, CancellationToken ct = default);

    /// <summary>按运行读取 seq 大于 <paramref name="afterSeq"/> 的事件（增量时间线）</summary>
    Task<IReadOnlyList<AiExecutionEventRow>> ListByRunAfterAsync(long runId, long afterSeq, CancellationToken ct = default);
}

/// <summary>
/// 节点能力端口集合：由 AI 层适配器实现并装配（<c>MudAdmin.AI</c>），模块只依赖契约。
/// <para>
/// 检索端口可空：仅 graph 中存在 <c>Retrieval</c> 节点时才装配；
/// 其余端口缺失属于装配缺陷，应在装配期失败而不是留到运行期。
/// </para>
/// </summary>
public sealed record AiNodePorts(
    IAiNodeModelInvoker Model,
    IAiNodeAgentRunner Agent,
    IAiToolInvoker Tool,
    IKnowledgeRetriever? Retrieval,
    IAiNodeQuotaPort Quota,
    IAiNodeContentMaskPort Mask,
    /// <summary>引用绑定端口：可空，未装配知识模块时跳过 grounding 后处理。</summary>
    IAiCitationBinder? CitationBinder = null);

/// <summary>
/// 编排接管结果：<paramref name="Stream"/> 非空即由编排执行本次请求。
/// </summary>
public sealed record AiOrchestrationDispatch(IAsyncEnumerable<AiChatStreamChunk> Stream);

/// <summary>
/// 编排运行入口（graph 模式分流点）：由 <c>modules/AiOrchestration</c> 实现，
/// <c>MudAdmin.AI</c> 只依赖接口并按发布快照 <c>OrchestrationMode</c> 分流，避免反向引用模块程序集。
/// 返回 null 表示本次请求不是 graph 模式，仍由既有对话引擎处理。
/// </summary>
public interface IAiOrchestrationRunner
{
    /// <summary>
    /// 尝试接管流式请求；非 graph 模式或编排总闸关闭返回 null。
    /// <paramref name="prepared"/> 为 AI 层已装配好的运行上下文（端口/历史/知识配置），
    /// 为空时由实现自行解析（控制器直连入口）。
    /// </summary>
    Task<AiOrchestrationDispatch?> TryDispatchStreamAsync(
        AiChatRequest request, AiOrchestrationPreparedRun? prepared = null, CancellationToken ct = default);

    /// <summary>
    /// 尝试接管非流式请求；非 graph 模式返回 null。挂起时抛 <see cref="AiChatException"/>
    /// （错误码 <see cref="AiChatErrorCodes.WaitingUser"/>）。
    /// </summary>
    Task<AiChatReply?> TryDispatchAsync(
        AiChatRequest request, AiOrchestrationPreparedRun? prepared = null, CancellationToken ct = default);

    /// <summary>按运行 ID 拉取挂起快照（断线重连重渲染待办卡片）</summary>
    Task<AiOrchestrationPendingSnapshot?> GetPendingSnapshotAsync(long runId, CancellationToken ct = default);

    /// <summary>恢复挂起运行：注入用户数据并按幂等键推进一次</summary>
    Task<AiOrchestrationResumeResult> ResumeAsync(
        long runId, AiOrchestrationResumeRequest request, CancellationToken ct = default);
}

/// <summary>
/// 发布体检用编排编译端口：由 <c>modules/AiOrchestration</c> 的唯一编译器
/// <c>AiWorkflowCompiler</c> 实现并注册，<c>MudAdmin.Application</c> 只依赖本接口——
/// 保存/发布体检与画布即时校验共用同一套拒绝矩阵，禁止在应用层复制编译规则。
/// </summary>
public interface IAiWorkflowCompilePort
{
    /// <summary>编译图 DSL；失败时 <see cref="AiOrchestrationCompileResult.Success"/> 为 false 且 Issues 非空。</summary>
    AiOrchestrationCompileResult Compile(AiWorkflowDsl? dsl);
}
