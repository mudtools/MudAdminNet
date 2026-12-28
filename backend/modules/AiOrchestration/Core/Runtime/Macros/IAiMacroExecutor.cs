using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Runtime.Scheduling;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Macros;

/// <summary>Loop/Parallel 宏类型判定。</summary>
internal static class AiMacroSupport
{
    public static bool IsMacro(string type) => string.Equals(type, AiNodeTypes.Loop, StringComparison.Ordinal)
                                                || string.Equals(type, AiNodeTypes.Parallel, StringComparison.Ordinal);
}

/// <summary>子图一轮（Loop 的一次迭代 / Parallel 的一个数组项）的执行结果。</summary>
internal readonly record struct PassOutcome(
    bool Ok,
    string? FailureCode,
    string? FailureMessage,
    string? FailedChildId,
    AiNodeSuspend? Suspend,
    string Result,
    bool FailFast,
    IReadOnlyList<string> RoundCompleted);

/// <summary>宏一次执行的归一化结果；<paramref name="Truncated"/> 表示达到 maxIterations 上限被截断。</summary>
internal readonly record struct MacroExecution(AiNodeExecutionData Data, bool Truncated);

/// <summary>
/// 宏执行上下文：宏节点对应的分支执行上下文（画布即宏的递进画布）+ 子图形状 + 子图调度入口 + 续跑载荷。
/// </summary>
internal sealed record MacroContext(
    BranchExecution Execution,
    IAiBranchRunner Branches,
    SubgraphShape Shape,
    JsonElement? ResumePayload);

/// <summary>
/// 宏执行契约：Loop/Parallel 各自实现迭代与并发语义，共用同一套「异常收敛 + 截断收口 + 完成回调」骨架。
/// </summary>
internal interface IAiMacroExecutor
{
    /// <summary>本执行器支持的节点类型。</summary>
    string NodeType { get; }

    /// <summary>执行宏节点，返回与顶层节点一致的归一化结果。</summary>
    Task<InFlightOutcome> RunAsync(BranchExecution execution, IAiBranchRunner branches);
}
