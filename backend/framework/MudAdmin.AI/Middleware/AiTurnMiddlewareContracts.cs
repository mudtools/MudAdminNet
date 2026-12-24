using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Tools;

namespace MudAdmin.AI.Middleware;

/// <summary>
/// BeforeAgent 装配草稿：本次尝试的指令、工具集、直返表与会话摘要前缀。
/// 中间件只能改本对象，不直接持有轮级状态；工具与预算等可变状态仍在
/// <see cref="AiTurnAttemptScope"/>（每次模型尝试新建）。
/// </summary>
internal sealed class AiTurnAgentDraft
{
    public AiTurnAgentDraft(AiTurnAttemptScope scope, AiModelDescriptor model, AiTurnPreparation preparation)
    {
        Scope = scope;
        Model = model;
        Preparation = preparation;
    }

    /// <summary>本次尝试的轮级作用域（提案槽位/各类预算/检索账本）。</summary>
    public AiTurnAttemptScope Scope { get; }

    /// <summary>本次尝试实际生效的模型。</summary>
    public AiModelDescriptor Model { get; }

    /// <summary>准备阶段冻结的请求上下文（智能体、作用域、知识/记忆产物）。</summary>
    public AiTurnPreparation Preparation { get; }

    /// <summary>系统指令；为空表示沿用解析阶段结果。</summary>
    public string? Instructions { get; set; }

    /// <summary>本次尝试下发的工具集。</summary>
    public List<AITool> Tools { get; set; } = [];

    /// <summary>
    /// 直返表：精确匹配的用户输入 → 直接回复。命中时引擎短路模型调用；
    /// 默认中间件不写该表，行为与既有链路完全一致。
    /// </summary>
    public Dictionary<string, string>? DirectReturn { get; set; }

    /// <summary>会话摘要前缀（SummarizationMiddleware 填充）。</summary>
    public string? Summary { get; set; }

    /// <summary>历史装配结果（含待压缩草稿），供 SummarizationMiddleware 使用。</summary>
    public AiHistoryAssembly? History { get; set; }
}

/// <summary>一次工具调用入参：描述符（授权键/是否写）+ 运行期函数 + 参数。</summary>
internal sealed record AiToolInvocation(
    AiToolDescriptor Descriptor,
    AIFunction Function,
    AIFunctionArguments Arguments);

/// <summary>工具洋葱的内层委托：执行剩余中间件与最终函数调用。</summary>
internal delegate ValueTask<AiToolExecution> AiToolInvokeNext(AiToolInvocation invocation,
    CancellationToken cancellationToken);

/// <summary>
/// 一次工具执行的结果口径：结果对象、闭合结果级别、错误码、耗时与结果字符数。
/// 指标归因与技能引导只依赖本对象，不再从文本反推。
/// </summary>
internal sealed record AiToolExecution(object? Result, string Outcome, string? ErrorCode,
    double ElapsedMs, int Chars)
{
    public const string Success = "success";
    public const string BudgetExhausted = "budget_exhausted";
    public const string Timeout = "timeout";
    public const string Failed = "failed";
}

/// <summary>一轮模型服务完成后的结果口径（AfterAgent 钩子输入输出）。</summary>
internal sealed record AiTurnAgentOutcome(
    bool Success,
    string Answer,
    string? Reasoning,
    int InputTokens,
    int OutputTokens,
    Exception? Error);

/// <summary>
/// 可组合对话中间件：六个固定钩子，默认空实现保证按需覆写。
/// 顺序由 <see cref="Order"/> 决定，默认收敛为
/// Telemetry → Guard → Approval → Reduction → Skill → SubAgent → DynamicTool → Summarization。
/// </summary>
internal interface IAiTurnMiddleware
{
    /// <summary>执行顺序（升序）；同序号按注册顺序稳定排列。</summary>
    int Order => 1000;

    /// <summary>智能体启动前：可改指令 / 工具集 / 直返表 / 摘要前缀。</summary>
    ValueTask<AiTurnAgentDraft> BeforeAgentAsync(AiTurnAttemptScope scope, AiTurnAgentDraft draft,
        CancellationToken ct) => new(draft);

    /// <summary>模型输入重写：在消息进入模型调用前改写内容。</summary>
    ValueTask<string> BeforeModelRewriteAsync(AiTurnAttemptScope scope, string content,
        CancellationToken ct) => new(content);

    /// <summary>模型输出重写：在归一化事件进入引擎事件循环前改写。</summary>
    ValueTask<AiModelStreamEvent> AfterModelRewriteAsync(AiTurnAttemptScope scope, AiModelStreamEvent modelEvent,
        CancellationToken ct) => new(modelEvent);

    /// <summary>
    /// 装饰模型调用（遥测/重试/降级/状态守卫）。泛型结果同时覆盖非流式聚合结果与流式会话，
    /// 保证两条链路共用同一处装饰编排点。
    /// </summary>
    ValueTask<T> WrapModelAsync<T>(AiTurnAttemptScope scope, AiTurnAttemptPlan plan,
        Func<AiTurnAttemptPlan, CancellationToken, ValueTask<T>> next,
        CancellationToken ct) => next(plan, ct);

    /// <summary>工具调用洋葱：超时/审批/限流/结果削减/技能归因。</summary>
    ValueTask<AiToolExecution> ToolInvokeAsync(AiTurnAttemptScope scope, AiToolInvocation invocation,
        AiToolInvokeNext next, CancellationToken ct) => next(invocation, ct);

    /// <summary>本轮结束后：审计、指标与后续编排钩子。</summary>
    ValueTask<AiTurnAgentOutcome> AfterAgentAsync(AiTurnAttemptScope scope, AiTurnAgentOutcome outcome,
        CancellationToken ct) => new(outcome);
}

/// <summary>
/// 工具贡献者：中间件按请求贡献工具函数、工具元数据与直返表，
/// 由工具集构建阶段自动合并，来源与中间件解耦、免手工 Bind。
/// </summary>
internal interface IToolContributor
{
    /// <summary>贡献顺序（升序），先贡献者先进入工具集。</summary>
    int Order => 1000;

    /// <summary>贡献运行期工具函数；无贡献返回空集合。<paramref name="attemptScope"/> 为本尝试轮级状态。</summary>
    Task<IReadOnlyList<AiToolFunction>> ContributeToolsAsync(AiTurnToolsetRequest request,
        AiTurnAttemptScope attemptScope, CancellationToken ct)
        => Task.FromResult<IReadOnlyList<AiToolFunction>>(Array.Empty<AiToolFunction>());

    /// <summary>贡献仅元数据（授权页/运行时信息可见，但不参与本轮调用）。</summary>
    IReadOnlyList<AiToolDescriptor> ContributeToolInfos(AiTurnToolsetRequest request) => [];

    /// <summary>贡献直返表（精确匹配用户输入 → 直接回复）。</summary>
    bool ContributeReturnDirectly(AiTurnToolsetRequest request,
        out IReadOnlyDictionary<string, string>? table)
    {
        table = null;
        return false;
    }
}
