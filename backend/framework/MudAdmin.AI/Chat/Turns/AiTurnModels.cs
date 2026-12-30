using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.AI.Ports;
using MudAdmin.AI.Middleware;
using MudAdmin.AI.Tools;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>
/// 一轮对话（或子智能体子轮）的调用上下文：父子轮归因、引用深度上限与预览语义。
/// <para><see cref="IsSubAgentThread"/> 由 <see cref="Depth"/> 派生，避免以「归因对象是否存在」误判根轮。</para>
/// </summary>
internal sealed record AiTurnCallContext(
    long TurnId, long? ParentTurnId, int Depth, int MaxReferenceDepth, long? SubAgentId, bool Preview)
{
    /// <summary>深度上限缺省：发布快照未声明时沿用内部调优值（不落配置）。</summary>
    public const int DefaultMaxReferenceDepth = 8;

    /// <summary>子智能体链路会话标记：深度大于 0 才是子轮。</summary>
    public bool IsSubAgentThread => Depth > 0;

    /// <summary>根轮上下文：顶层请求深度为 0、无父行归属。</summary>
    public static AiTurnCallContext Root(IIdGenerator ids)
        => new(ids.NextId(), null, 0, DefaultMaxReferenceDepth, null, false);
}

/// <summary>
/// 一次请求的准备结果（准备阶段只执行一次）：归一化输入、智能体与作用域解析、
/// 知识检索与记忆召回的产物在此冻结，供主模型与各次降级尝试共享。
/// 子链标记不落在本对象上，统一由 <see cref="AiTurnCallContext.IsSubAgentThread"/> 派生。
/// </summary>
internal sealed record AiTurnPreparation(
    string SessionId,
    bool Preview,
    string UserContent,
    string? AttachmentsJson,
    IReadOnlyList<AiResolvedAttachment> Attachments,
    AiPublishedAgent Agent,
    AiChatScope Scope,
    string ChatMode,
    IReadOnlyList<AiChatHistoryMessage> KnowledgeContext,
    IReadOnlyList<AiChatHistoryMessage> MemoryContext,
    IReadOnlyList<AiChatCitation> Citations,
    string? NoHitReply,
    AiSamplingOverride? SamplingOverride = null,
    AiAutoRunContext? AutoRun = null,
    /// <summary>有效检索模式（准备阶段冻结：prefetch 预注入 / agentic 工具检索）。</summary>
    string RetrievalMode = AiRetrievalModes.Prefetch,
    /// <summary>Agentic 深度档位（随模式一并冻结，降级重投不再重新裁决）。</summary>
    string AgenticDepth = AiAgenticDepths.Medium)
{
    /// <summary>技能引导归因器：装配阶段登记、对话阶段去重回写；跨本轮多次尝试共享。</summary>
    public AiSkillGuidanceTracker? SkillGuidance { get; init; }

    /// <summary>
    /// 动态工具检索已挂载的工具键（跨模型尝试共享）：首轮 search_tools 命中后写入，
    /// 后续尝试（含降级重投）装配时并入可调用集。
    /// </summary>
    public List<string>? DynamicMountedTools { get; init; }

    /// <summary>
    /// Push 运行句柄（仅长任务/自动运行轮次在准备阶段登记；交互短问答与子轮为 null）。
    /// 随准备结果冻结，主模型与各次降级尝试沿用同一运行行，不在异步流之间隐式传递。
    /// </summary>
    internal MudAdmin.AI.Runtime.AiPushTurnHandle? Push { get; init; }

    /// <summary>
    /// 交互对话运行句柄（仅顶层交互短流在控制器登记；子轮与预览为 null）。
    /// 与 Push 互不影响：Push 是长任务/自动运行的 DB 权威，Run 是进程内交互注册。
    /// </summary>
    internal IAiTurnRunHandle? Run { get; init; }
}

/// <summary>
/// 单个模型尝试的执行计划：每次尝试（主模型 + 每次降级重投）一份，
/// 携带本次尝试独有的 <see cref="AttemptScope"/>，父子轮与降级链互不共享。
/// </summary>
internal sealed record AiTurnAttemptPlan(
    AiTurnPreparation Preparation,
    AiTurnCallContext Call,
    AiModelDescriptor Model,
    string? Instructions,
    string ChatMode,
    AiAgentModelParameters EffectiveParameters,
    IReadOnlyList<AITool> Tools,
    IReadOnlyList<ChatMessage> Messages,
    bool ContextReset,
    AiChatScope Scope,
    AiTurnAttemptScope AttemptScope,
    /// <summary>直返回复：命中 BeforeAgent 直返表时引擎短路模型调用，按成功终帧收尾。</summary>
    string? DirectReply = null,
    /// <summary>实际降级链（如 m1→m2）；未降级为 null，由引擎在每次重投后回写。</summary>
    string? DegradedFrom = null,
    /// <summary>本次尝试拼装上下文的分类 token 快照 JSON，随成功落库写入会话。</summary>
    string? ContextBreakdownJson = null);

/// <summary>
/// 请求归一化后的入参快照：会话标识规范化、预览判定与本轮原始输入冻结在此，
/// 后续阶段只消费本对象，不再回读可变请求。
/// </summary>
internal sealed record AiTurnPreparedInput(
    string UserContent,
    IReadOnlyList<AiChatAttachment> Attachments,
    string AttachmentsJson,
    bool Preview,
    string SessionId,
    long AgentId,
    long? KnowledgeBaseId,
    string? ModelKey,
    AiSamplingOverride? Override,
    long? PreviewAgentVersionId,
    AiAutoRunContext? AutoRun = null);

/// <summary>
/// 智能体与模型解析结果：发布快照、作用域、生效模型（快照参数 + 本轮覆盖）、
/// 指令与模式协议段、会话工作模式与引用深度上限。
/// </summary>
internal sealed record AiAgentTurnResolution(
    AiPublishedAgent Agent,
    AiChatScope Scope,
    AiModelDescriptor Model,
    string? Instructions,
    string ChatMode,
    AiAgentModelParameters EffectiveParameters,
    int MaxReferenceDepth,
    /// <summary>有效检索模式（快照归一 + 部署总闸降级，prefetch 为默认）。</summary>
    string RetrievalMode,
    /// <summary>有效 Agentic 深度档位（low/medium/high，仅 agentic 生效）。</summary>
    string AgenticDepth);

/// <summary>
/// 每次尝试的轮级可变状态：工具预算、提案槽位、文档预算与子智能体统计队列。
/// 由执行引擎在每次尝试新建，杜绝「降级模型一上来预算已耗尽」与并发轮次串状态。
/// </summary>
internal sealed class AiTurnAttemptScope
{
    public required AiTurnToolScope ToolScope { get; init; }

    public required AiToolTurnBudget ToolBudget { get; init; }

    /// <summary>单次工具调用超时（随尝试冻结，护栏中间件按此执行）。</summary>
    public required TimeSpan ToolTimeout { get; init; }

    /// <summary>单条工具结果字符硬上限（与本轮剩余预算取小）。</summary>
    public required int ToolHardCap { get; init; }

    /// <summary>自动运行工具次数闸门；交互链路为 null（不限次）。</summary>
    public AiAutoRunBudget? AutoRun { get; init; }

    /// <summary>动态工具检索状态（超阈值时启用，候选集已按授权口径裁剪）。</summary>
    public AiDynamicToolSearchState? DynamicSearch { get; init; }

    /// <summary>子智能体调用上下文（含本轮流式统计队列）；无可用子智能体时为 null。</summary>
    public required AiSubAgentCallContext? SubContext { get; init; }

    /// <summary>本轮可用子智能体 agentId → 展示名（供 tool_call/tool_result 帧解析）。</summary>
    public required IReadOnlyDictionary<long, string> SubAgentNames { get; init; }

    /// <summary>
    /// 本次尝试的检索账本：Agentic 模式多轮命中的稳定 <c>[ID:n]</c> 与字符/轮次预算口径；
    /// 由执行引擎在每次尝试新建，终帧引用绑定按此构造注入片段。
    /// </summary>
    public required AiRetrievalLedger Retrieval { get; init; }

    /// <summary>
    /// Push 运行句柄（仅长任务/自动运行轮次由引擎从当前异步流绑定）：
    /// 安全边界的纠偏消费、分级停止与心跳都经此对象，未启用 Push 时为 null。
    /// </summary>
    internal MudAdmin.AI.Runtime.AiPushTurnHandle? Push { get; set; }

    /// <summary>交互对话运行句柄（顶层短流从准备结果带入，降级重投沿用同一内存句柄）。</summary>
    internal IAiTurnRunHandle? Run { get; set; }

    /// <summary>本轮输出端（引擎绑定，供 Push 等场景补发阶段帧）；非流式回复聚合端同样适用。</summary>
    internal IAiTurnEventSink? Sink { get; set; }

    /// <summary>生效的单轮最大模型请求步数（Agentic 取深度预算，其余取模型步数配置）。</summary>
    public int MaxModelSteps { get; init; } = 20;

    /// <summary>Agentic 首次强制检索开关（仅预算含检索轮且挂载 search_knowledge 时由护栏生效）。</summary>
    public bool ForcedFirstRetrieval { get; init; }

    /// <summary>只读工具并发上限（写/执行/网络共用单飞门）。</summary>
    public int MaxParallelReadOnly { get; init; } = 4;

    /// <summary>工具并发门（随尝试惰性创建并复用，跨尝试隔离）。</summary>
    public AiToolConcurrencyGate? ConcurrencyGate { get; set; }

    /// <summary>终答合成兜底配置（由工具集构建阶段按当前快照冻结下发）。</summary>
    public AiModelSynthesisOptions Synthesis { get; init; } = new();

    /// <summary>Agentic 五维预算（仅 Agentic 模式非空，供工具侧轮次/字符/墙钟判定）。</summary>
    public AiAgenticBudget? AgenticBudget { get; init; }

    /// <summary>编译证据探测用的检索端口（按当轮作用域选取；未注入时不执行探测）。</summary>
    public IKnowledgeRetriever? ProbeRetriever { get; init; }

    /// <summary>编译证据探测用的 Claim 只读端口。</summary>
    public IAiKnowledgeClaimReader? ProbeClaimReader { get; init; }

    /// <summary>Agentic 护栏配置（含编译证据探测开关与阈值，随尝试冻结）。</summary>
    public AiRagAgenticOptions? AgenticOptions { get; init; }
}
