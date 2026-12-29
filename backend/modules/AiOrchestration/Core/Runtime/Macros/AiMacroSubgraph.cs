using System.Text.Json;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components.Nodes.Gates;
using MudAdmin.Modules.AiOrchestration.Runtime.Scheduling;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Macros;

/// <summary>宏子图形状：子节点、游标索引与仅属于本作用域的内/出边。</summary>
internal sealed record SubgraphShape(
    IReadOnlyList<AiCompiledNode> Children,
    IReadOnlyDictionary<string, int> CursorOf,
    IReadOnlyDictionary<string, IReadOnlyList<AiCompiledEdge>> Incoming,
    IReadOnlyDictionary<string, IReadOnlyList<AiCompiledEdge>> Outgoing,
    string EntryId,
    IReadOnlyList<AiCompiledNode> Exits,
    /// <summary>宏级 failFast：为 false 时子节点失败只记 failedNodes 并剪枝，不整体快速失败。</summary>
    bool FailFast);

/// <summary>
/// 宏子图调度：仅在本作用域入边/出边上做入度计数与就绪推进，门选路复用 <see cref="AiBranchRouter"/>，
//  子节点经 <see cref="IAiBranchRunner"/> 执行（与顶层同一份分支语义）。
/// </summary>
internal static class AiMacroSubgraph
{
    public static SubgraphShape BuildShape(AiCompiledWorkflow workflow, AiCompiledNode macro)
    {
        var cursorOf = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < workflow.Nodes.Count; index++)
        {
            cursorOf[workflow.Nodes[index].NodeId] = index;
        }

        var children = workflow.Nodes.Where(node => string.Equals(node.ParentId, macro.NodeId, StringComparison.Ordinal))
            .ToList();
        var ids = new HashSet<string>(children.Select(static child => child.NodeId), StringComparer.Ordinal);

        var incoming = new Dictionary<string, IReadOnlyList<AiCompiledEdge>>(StringComparer.Ordinal);
        var outgoing = new Dictionary<string, IReadOnlyList<AiCompiledEdge>>(StringComparer.Ordinal);
        foreach (var child in children)
        {
            incoming[child.NodeId] = [];
            outgoing[child.NodeId] = [];
        }

        foreach (var edge in workflow.Edges)
        {
            if (!ids.Contains(edge.From) || !ids.Contains(edge.To))
            {
                continue;
            }

            outgoing[edge.From] = [.. outgoing[edge.From], edge];
            incoming[edge.To] = [.. incoming[edge.To], edge];
        }

        var entries = children.Where(child => incoming[child.NodeId].Count == 0).ToList();
        var exits = children.Where(child => outgoing[child.NodeId].Count == 0)
            .OrderBy(child => cursorOf[child.NodeId]).ToList();
        if (entries.Count != 1 || exits.Count == 0)
        {
            // 编译期已校验；此处仅作为「绕过编译器直接运行」的兜底。
            throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.NodeFailed,
                $"宏子图结构非法（入口 {entries.Count} 个，出口 {exits.Count} 个）：{macro.NodeId}");
        }

        return new SubgraphShape(children, cursorOf, incoming, outgoing, entries[0].NodeId, exits,
            AiWorkflowRunSupport.FailFastOf(macro));
    }

    /// <summary>宏内负向剪枝：把失败节点在子图内的后继标记为跳过，避免其永远不就绪造成本轮空转。</summary>
    public static void PruneSubtree(SubgraphShape shape, AiCanvasState passCanvas, string nodeId)
    {
        if (!shape.Children.Any(child => string.Equals(child.NodeId, nodeId, StringComparison.Ordinal)))
        {
            return;
        }

        if (passCanvas.SkippedNodes.Contains(nodeId))
        {
            return;
        }

        passCanvas.MarkSkipped(nodeId);
        foreach (var edge in shape.Outgoing[nodeId])
        {
            PruneSubtree(shape, passCanvas, edge.To);
        }
    }

    /// <summary>
    /// 子图一轮调度：<paramref name="resumeCompleted"/> 为本轮已完成子节点集合（恢复轮以挂起前集合为种子，同时持续累积）。
    /// 子节点快速失败原样上抛给宏层；<c>failFast:false</c> 失败记录后负向剪枝，本轮继续执行其余可达节点。
    /// </summary>
    public static async Task<PassOutcome> RunPassAsync(MacroContext macro, AiCanvasState passCanvas,
        HashSet<string>? resumeCompleted)
    {
        // 画布的 CompletedNodes/Outputs 是跨迭代累积的（Loop 单张递进画布），不能直接当作本轮完成集合，
        // 否则恢复轮会把挂起轮尚未执行的节点误判为已完成而整批跳过。
        var roundCompleted = resumeCompleted ?? new HashSet<string>(StringComparer.Ordinal);
        var completed = new HashSet<string>(roundCompleted, StringComparer.Ordinal);

        var remaining = new Dictionary<string, int>(StringComparer.Ordinal);
        var ready = new PriorityQueue<string, int>();
        foreach (var child in macro.Shape.Children)
        {
            if (completed.Contains(child.NodeId))
            {
                continue;
            }

            var count = 0;
            foreach (var edge in macro.Shape.Incoming[child.NodeId])
            {
                if (!completed.Contains(edge.From))
                {
                    count++;
                }
            }

            remaining[child.NodeId] = count;
            if (count == 0)
            {
                ready.Enqueue(child.NodeId, macro.Shape.CursorOf[child.NodeId]);
            }
        }

        while (ready.Count > 0)
        {
            if (AiWorkflowRunSupport.BudgetExceeded(passCanvas, macro.Execution.Request, macro.Execution.Run.Clock,
                    macro.Execution.Run.StartedAt))
            {
                throw new AiWorkflowExecutionException(
                    AiWorkflowRunSupport.BudgetStopCode(passCanvas, macro.Execution.Request,
                        macro.Execution.Run.Clock, macro.Execution.Run.StartedAt),
                    "宏内运行预算越限");
            }

            ready.TryDequeue(out var childId, out _);
            if (passCanvas.SkippedNodes.Contains(childId!))
            {
                continue;
            }

            var child = macro.Execution.Workflow.NodesById[childId!];
            // 宏内子节点带 parentId，不参与顶层延迟流式候选判定，此处传 null。
            var passExecution = macro.Execution with { Canvas = passCanvas };
            var outcome = await macro.Branches.RunAsync(passExecution with
            {
                Node = child,
                Cursor = macro.Shape.CursorOf[childId!],
                Resume = passExecution.ChildResume(child, macro.ResumePayload),
                ResumeTargetNodeId = null,
                AllowStreaming = false,
                SuppressFailFast = !macro.Shape.FailFast
            }).ConfigureAwait(false);

            if (outcome.Suspend is not null)
            {
                return new PassOutcome(false, null, null, childId, outcome.Suspend, string.Empty,
                    FailFast: false, [.. roundCompleted]);
            }

            if (outcome.FailureCode is not null)
            {
                var failure = await ApplyChildFailureAsync(macro, passCanvas, childId!, child, outcome, roundCompleted)
                    .ConfigureAwait(false);
                if (failure is { } failed)
                {
                    return failed;
                }

                continue;
            }

            AiWorkflowRunSupport.MergeBranch(passCanvas, outcome.Canvas, includeVariables: true);
            // 子节点输出必须落进本子图画布：宏摘要（ExitResult）、下游 {{子节点.字段}} 引用、
            // 以及续跑完成集合（Outputs.Keys）都以此为唯一事实来源。
            passCanvas.SetOutput(childId!, AiWorkflowRunSupport.ToOutput(outcome.Data!));
            passCanvas.MarkCompleted(childId!);
            completed.Add(childId!);
            roundCompleted.Add(childId!);

            if (AiGateConditions.IsGate(child.Type))
            {
                var route = AiBranchRouter.Resolve(macro.Shape.Outgoing[childId!], child, outcome.Data!.NextNodeId);
                if (route.Kind is AiGateRouteKind.Matched or AiGateRouteKind.Default)
                {
                    if (macro.Execution.Observer is not null)
                    {
                        await macro.Execution.Observer.BranchMatchedAsync(child, route.Edge!.To, route.Edge.Condition,
                            macro.Execution.Ct).ConfigureAwait(false);
                    }

                    Release(route.Edge!.To);
                    continue;
                }

                // 零命中策略：显式 failOnNoMatch=false 只剪枝不失败；其余按宏级 failFast 与节点策略收敛。
                if (route.DeclaredFailOnNoMatch == false)
                {
                    continue;
                }

                const string code = AiOrchestrationRunCodes.ConditionNoMatch;
                passCanvas.AddFailedNode(new AiFailedNode(childId!, code, "分支门零命中且无默认边"));
                passCanvas.MarkSkipped(childId!);
                return new PassOutcome(false, code, "分支门零命中且无默认边", childId, null, string.Empty,
                    FailFast: macro.Shape.FailFast && AiWorkflowRunSupport.FailFastOf(child), [.. roundCompleted]);
            }

            foreach (var edge in macro.Shape.Outgoing[childId!])
            {
                Release(edge.To);
            }
        }

        return new PassOutcome(true, null, null, null, null, AiMacroRuntime.ExitResult(passCanvas, macro.Shape.Exits),
            FailFast: false, [.. roundCompleted]);

        void Release(string next)
        {
            if (!remaining.TryGetValue(next, out var left))
            {
                return;
            }

            left -= 1;
            remaining[next] = left;
            if (left == 0)
            {
                ready.Enqueue(next, macro.Shape.CursorOf[next]);
            }
        }
    }

    private static async Task<PassOutcome?> ApplyChildFailureAsync(MacroContext macro, AiCanvasState passCanvas,
        string childId, AiCompiledNode child, InFlightOutcome outcome, HashSet<string> roundCompleted)
    {
        if (macro.Execution.Observer is not null && !outcome.FailureNotified
            && outcome.FailureCode != AiOrchestrationRunCodes.WallClockExceeded)
        {
            await macro.Execution.Observer.NodeFailedAsync(child, outcome.FailureCode!,
                outcome.FailureMessage ?? string.Empty, outcome.FailFast, macro.Execution.Ct).ConfigureAwait(false);
        }

        if (outcome.FailureCode == AiOrchestrationRunCodes.WallClockExceeded)
        {
            return new PassOutcome(false, outcome.FailureCode, outcome.FailureMessage, childId, null,
                string.Empty, FailFast: true, [.. roundCompleted]);
        }

        AiWorkflowRunSupport.MergeBranch(passCanvas, outcome.Canvas, includeVariables: false);
        passCanvas.AddFailedNode(new AiFailedNode(childId, outcome.FailureCode!,
            outcome.FailureMessage ?? string.Empty));
        passCanvas.MarkSkipped(childId);
        if (outcome.FailFast || AiWorkflowRunSupport.IsAttention(outcome.FailureCode!))
        {
            return new PassOutcome(false, outcome.FailureCode, outcome.FailureMessage, childId, null,
                string.Empty, FailFast: true, [.. roundCompleted]);
        }

        // failFast:false：记录在 failedNodes/时间线，剪枝其后继，宏不因此整体失败（最终状态由顶层按失败明细收敛）。
        PruneSubtree(macro.Shape, passCanvas, childId);
        return null;
    }
}
