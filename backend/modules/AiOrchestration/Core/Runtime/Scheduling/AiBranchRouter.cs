using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components.Nodes;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Scheduling;

/// <summary>分支门选路结果类别。</summary>
internal enum AiGateRouteKind
{
    /// <summary>命中显式后继（门已给出 nextNodeId 且出边存在）。</summary>
    Matched,

    /// <summary>门给出了 nextNodeId 但出边不存在：仅顶层按「指向不存在的后继」硬失败。</summary>
    MatchedMissing,

    /// <summary>零命中但存在无条件默认边。</summary>
    Default,

    /// <summary>零命中且无默认边。</summary>
    NoMatch,
}

/// <summary>分支门选路结果：命中的出边与「未声明 failOnNoMatch=false」的节点策略。</summary>
internal readonly record struct AiGateRoute(AiGateRouteKind Kind, AiCompiledEdge? Edge, bool? DeclaredFailOnNoMatch);

/// <summary>
/// 分支门选路唯一实现：把原先在顶层调度（ApplyGateAsync）与宏内子图调度中各写一遍的
/// 「nextNodeId 命中 / 默认边兜底 / 零命中策略」判定收敛到一处，两侧只保留各自的副作用差异。
/// </summary>
internal static class AiBranchRouter
{
    public static AiGateRoute Resolve(IReadOnlyList<AiCompiledEdge> outgoing, AiCompiledNode node,
        string? matchedNodeId)
    {
        var declared = AiNodeParams.BoolParam(node, "failOnNoMatch");

        if (!string.IsNullOrEmpty(matchedNodeId))
        {
            var matched = AiWorkflowRunSupport.FindEdge(outgoing, matchedNodeId);
            return matched is null
                ? new AiGateRoute(AiGateRouteKind.MatchedMissing, null, declared)
                : new AiGateRoute(AiGateRouteKind.Matched, matched, declared);
        }

        var defaultEdge = AiWorkflowRunSupport.FindDefaultEdge(outgoing);
        return defaultEdge is not null
            ? new AiGateRoute(AiGateRouteKind.Default, defaultEdge, declared)
            : new AiGateRoute(AiGateRouteKind.NoMatch, null, declared);
    }
}
