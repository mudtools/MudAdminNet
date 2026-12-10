using System.Collections.Concurrent;

namespace MudAdmin.Api.Contracts.Ai;

/// <summary>
/// 子智能体调用结果（PRD-23 §3.1）：只回传文本与本次用量，
/// 子轮不写聊天历史、不复用父会话；用量由实现侧落 <c>sys_ai_usage</c>（带父子归因）。
/// </summary>
public sealed record AiSubAgentResult(string Text, int InputTokens, int OutputTokens);

/// <summary>
/// 子智能体调用展示信息（PRD-23 §3.1 / T4）：流式帧携带，供对话时间线展示
/// 「已调用子智能体 X（耗时 / token）」；不含结果正文，避免长文本进 SSE。
/// </summary>
public sealed record AiSubAgentCallInfo(
    string Name,
    double DurationMs,
    int InputTokens,
    int OutputTokens);

/// <summary>
/// 子智能体调用上下文：父轮用量行标识 + 当前引用深度 + 深度上限 + 会话标识。
/// 由对话链路每轮构造后随工具装配传入，避免目录持有易变状态。
/// </summary>
public sealed record AiSubAgentCallContext(long ParentTurnId, int Depth, string SessionId, int MaxReferenceDepth,
    bool Preview = false)
{
    /// <summary>子智能体独立 threadId：{c sessionId}_agent_{agentId}（PRD-23 §3.1）</summary>
    public string ThreadIdFor(long agentId) => $"{SessionId}_agent_{agentId}";

    /// <summary>
    /// 本轮已完成调用的展示信息队列：工具侧在完成时入队，流式客户端在 tool_result 帧出队一条，
    /// 用于把子智能体名称/耗时/token 带给前端时间线（并发下按完成顺序消费，仅影响展示归属）。
    /// </summary>
    public ConcurrentQueue<AiSubAgentCallInfo> Invocations { get; } = new();

    /// <summary>登记一次子智能体调用结果（由工具委托在完成时调用）。</summary>
    public void EnqueueInvocation(AiSubAgentCallInfo info) => Invocations.Enqueue(info);
}

/// <summary>
/// 子智能体调用端口（PRD-23 §3.1）：输入子智能体发布快照 + 用户输入 + 独立 threadId，
/// 以 <c>ChatClientAgent</c> 独立会话运行（不复用父会话历史），输出文本结果与用量。
/// <para>
/// 端口定义在 Api.Contracts，实现位于 <c>MudAdmin.Ai</c>（Microsoft Agent Framework 只允许存在于该适配器）。
/// 实现侧负责：深度超限抛 <see cref="AiChatErrorCodes.AgentDepthExceeded"/>、
/// 子智能体不可用抛 <see cref="AiChatErrorCodes.SubAgentUnavailable"/>、失败降级返回可读文本而非堆栈。
/// </para>
/// </summary>
public interface IAiSubAgentInvoker
{
    Task<AiSubAgentResult> InvokeAsync(AiPublishedAgent subAgent, string input, string threadId,
        AiSubAgentCallContext context, CancellationToken ct = default);
}
