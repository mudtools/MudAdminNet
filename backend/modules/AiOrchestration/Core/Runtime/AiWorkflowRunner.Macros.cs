using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components.Nodes;
using MudAdmin.Modules.AiOrchestration.Components.Nodes.Gates;
using MudAdmin.Modules.AiOrchestration.Expressions;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiOrchestration.Runtime;

/// <summary>
/// 调度器的宏执行半边（S3b）：Loop/Parallel 由父宏节点 + ParentId 归属子节点构成子图，
/// 复用 <see cref="AiWorkflowRunner.RunBranchAsync"/> 调度子节点（顺序推进、fan_in 语义），
/// 区别只在于 Loop 使用单张递进画布实现有界迭代、Parallel 使用逐项克隆画布 + 信号量限流 + 按输入索引保序合并。
/// </summary>
public sealed partial class AiWorkflowRunner
{
    private const string ScopeItemKey = "item";
    private const string ScopeIndexKey = "index";

    private static class AiMacroSupport
    {
        public static bool IsMacro(string type) => string.Equals(type, AiNodeTypes.Loop, StringComparison.Ordinal)
                                                  || string.Equals(type, AiNodeTypes.Parallel, StringComparison.Ordinal);
    }

    /// <summary>Loop 一次执行的归一化结果；<paramref name="Truncated"/> 表示达到 maxIterations 上限被截断。</summary>
    private readonly record struct MacroExecution(AiNodeExecutionData Data, bool Truncated);

    /// <summary>子图一轮（Loop 的一次迭代 / Parallel 的一个数组项）的执行结果。</summary>
    private readonly record struct PassOutcome(
        bool Ok,
        string? FailureCode,
        string? FailureMessage,
        string? FailedChildId,
        AiNodeSuspend? Suspend,
        string Result,
        bool FailFast,
        IReadOnlyList<string> RoundCompleted);

    /// <summary>Loop 宏进度快照：下一轮索引、已完成轮结果、本轮已完成子节点（恢复时跳过用）。</summary>
    private sealed record AiLoopProgress(int Index, List<string> Results, List<string> RoundCompleted);

    /// <summary>Parallel 宏进度快照：条目、已完成项索引、逐项结果与挂起项的本轮已完成子节点。</summary>
    private sealed record AiParallelProgress(
        List<JsonElement> Items,
        List<int> Done,
        List<string> Results,
        int? SuspendIndex,
        List<string>? SuspendRoundCompleted);

    private sealed record SubgraphShape(
        IReadOnlyList<AiCompiledNode> Children,
        IReadOnlyDictionary<string, int> CursorOf,
        IReadOnlyDictionary<string, IReadOnlyList<AiCompiledEdge>> Incoming,
        IReadOnlyDictionary<string, IReadOnlyList<AiCompiledEdge>> Outgoing,
        string EntryId,
        IReadOnlyList<AiCompiledNode> Exits,
        /// <summary>宏级 failFast：为 false 时子节点失败只记 failedNodes 并剪枝，不整体快速失败。</summary>
        bool FailFast);

    private async Task<InFlightOutcome> RunMacroAsync(
        AiCompiledWorkflow workflow,
        AiCompiledNode node,
        int cursor,
        AiCanvasState branch,
        AiWorkflowRunRequest request,
        AiWorkflowRunContext run,
        AiWorkflowRunResume? resume,
        string? resumeTargetNodeId,
        IAiRunObserver? observer,
        CancellationToken ct)
    {
        var shape = BuildSubgraphShape(workflow, node);

        // 续跑进入宏：检查点载体是宏节点，真实被挂起的是宏内某个子节点。
        JsonElement? resumePayload = null;
        if (resume is not null && string.Equals(resume.NodeId, node.NodeId, StringComparison.Ordinal)
            && !string.IsNullOrEmpty(resumeTargetNodeId))
        {
            resumePayload = resume.Payload;
        }

        try
        {
            var execution = string.Equals(node.Type, AiNodeTypes.Loop, StringComparison.Ordinal)
                ? await ExecuteLoopAsync(workflow, node, shape, branch, request, run, resumePayload,
                    resumeTargetNodeId, observer, ct).ConfigureAwait(false)
                : await ExecuteParallelAsync(workflow, node, shape, branch, request, run, resumePayload,
                    resumeTargetNodeId, observer, ct).ConfigureAwait(false);

            if (execution.Truncated)
            {
                const string message = "Loop 达到 maxIterations 上限被截断";
                return new InFlightOutcome(node, branch, cursor,
                    execution.Data, AiOrchestrationRunCodes.LoopMaxIterations, message, FailFast: false, null);
            }

            if (observer is not null)
            {
                await observer.NodeFinishedAsync(node, execution.Data, cursor, ct).ConfigureAwait(false);
            }

            return new InFlightOutcome(node, branch, cursor,
                execution.Data, null, null, FailFast: true, execution.Data.Suspend);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (AiWorkflowExecutionException exception)
        {
            var failFast = IsAttention(exception.Code) || FailFastOf(node);
            if (observer is not null)
            {
                await observer.NodeFailedAsync(node, exception.Code, exception.Message, failFast, ct)
                    .ConfigureAwait(false);
            }

            return new InFlightOutcome(node, branch, cursor, null,
                exception.Code, exception.Message, failFast, null, FailureNotified: true);
        }
        catch (Exception exception)
        {
            if (observer is not null)
            {
                await observer.NodeFailedAsync(node, AiOrchestrationRunCodes.NodeFailed, exception.Message,
                    FailFastOf(node), ct).ConfigureAwait(false);
            }

            return new InFlightOutcome(node, branch, cursor, null,
                AiOrchestrationRunCodes.NodeFailed, exception.Message, FailFastOf(node), null, FailureNotified: true);
        }
    }

    /// <summary>
    /// Loop：iterations/itemsTemplate/while 至少其一（编译期已校验）；while 采用 do-while 语义，
    /// 每轮执行完子图后再判继续条件；达 maxIterations 时置 truncated 并由上层收敛 NeedsAttention。
    /// 迭代进度（下一轮索引 + 已完成轮结果 + 本轮已完成子节点）随画布落检查点，挂起恢复后从挂起轮继续。
    /// </summary>
    private async Task<MacroExecution> ExecuteLoopAsync(
        AiCompiledWorkflow workflow,
        AiCompiledNode macro,
        SubgraphShape shape,
        AiCanvasState canvas,
        AiWorkflowRunRequest request,
        AiWorkflowRunContext run,
        JsonElement? resumePayload,
        string? resumeTargetNodeId,
        IAiRunObserver? observer,
        CancellationToken ct)
    {
        var configuredMax = Math.Max(1, _options.MaxLoopIterations);
        var max = Math.Min(AiNodeParams.IntParam(macro, "maxIterations") ?? configuredMax, configuredMax);
        var fixedIterations = AiNodeParams.IntParam(macro, "iterations");
        var whileText = macro.StringParam("while");

        List<JsonElement>? items = null;
        var itemsTemplate = macro.StringParam("itemsTemplate");
        if (!string.IsNullOrEmpty(itemsTemplate))
        {
            items = await RenderItemsAsync(itemsTemplate, canvas, run, ct).ConfigureAwait(false);
        }

        // 续跑：进度由检查点画布带回，索引即挂起轮（下一轮待执行），结果只含此前已完成的迭代。
        var progress = RestoreLoopProgress(canvas, macro.NodeId);
        var results = progress?.Results ?? new List<string>();
        var index = progress?.Index ?? 0;
        var roundCompletedSeed = progress?.RoundCompleted;
        var truncated = false;

        while (true)
        {
            if (index >= max)
            {
                truncated = true;
                break;
            }

            if (fixedIterations is int limit && index >= limit)
            {
                break;
            }

            if (items is not null && index >= items.Count)
            {
                break;
            }

            canvas.SetScope(ScopeItemKey, items is not null ? items[index] : JsonNull());
            canvas.SetScope(ScopeIndexKey, NumberElement(index));

            // 仅恢复后的首轮沿用挂起前的本轮完成集合；其后各轮整图重跑（do-while 语义）。
            var roundCompleted = roundCompletedSeed is null
                ? new HashSet<string>(StringComparer.Ordinal)
                : new HashSet<string>(roundCompletedSeed, StringComparer.Ordinal);
            roundCompletedSeed = null;

            var pass = await RunSubgraphPassAsync(workflow, shape, canvas, request, run, resumePayload,
                resumeTargetNodeId, observer, ct, roundCompleted).ConfigureAwait(false);
            if (pass.Suspend is not null)
            {
                // 作用域保留：恢复仍在同一轮内继续；进度落画布，随宏节点检查点持久化。
                canvas.SetMacroProgress(macro.NodeId,
                    SerializeLoopProgress(new AiLoopProgress(index, results, roundCompleted.ToList())));
                return new MacroExecution(new AiNodeExecutionData(MacroSummary(index, truncated, results))
                {
                    Suspend = pass.Suspend
                }, truncated);
            }

            if (!pass.Ok)
            {
                throw new AiWorkflowExecutionException(pass.FailureCode!,
                    string.IsNullOrEmpty(pass.FailedChildId)
                        ? pass.FailureMessage!
                        : $"子图节点 {pass.FailedChildId} 失败：{pass.FailureMessage}");
            }

            results.Add(pass.Result);
            index++;

            if (whileText is not null && !EvaluateWhile(whileText, canvas, run))
            {
                break;
            }

            canvas.ClearScope();
        }

        canvas.ClearScope();
        canvas.ClearMacroProgress(macro.NodeId);
        return new MacroExecution(new AiNodeExecutionData(MacroSummary(index, truncated, results)), truncated);
    }

    /// <summary>
    /// Parallel：itemsTemplate 渲染为 JSON 数组后逐项执行；信号量按 maxConcurrency 限流，
    /// 全部完成后按输入索引顺序受控合并（输出顺序与输入严格对应），任一项快速失败即整体失败。
    /// 条目、已完成项与逐项结果随画布落检查点；续跑跳过已完成项（避免重复副作用），仅未完成项继续。
    /// </summary>
    private async Task<MacroExecution> ExecuteParallelAsync(
        AiCompiledWorkflow workflow,
        AiCompiledNode macro,
        SubgraphShape shape,
        AiCanvasState canvas,
        AiWorkflowRunRequest request,
        AiWorkflowRunContext run,
        JsonElement? resumePayload,
        string? resumeTargetNodeId,
        IAiRunObserver? observer,
        CancellationToken ct)
    {
        var progress = RestoreParallelProgress(canvas, macro.NodeId);
        List<JsonElement> items;
        if (progress is not null)
        {
            items = progress.Items;
        }
        else
        {
            var itemsTemplate = macro.StringParam("itemsTemplate")
                ?? throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.MacroItemsInvalid,
                    "Parallel 缺少 itemsTemplate");
            items = await RenderItemsAsync(itemsTemplate, canvas, run, ct).ConfigureAwait(false);
        }

        var done = progress?.Done ?? [];
        var results = NormalizeResults(progress?.Results, items.Count);
        var suspendIndex = progress?.SuspendIndex;
        var suspendRoundCompleted = progress?.SuspendRoundCompleted;

        var concurrency = Math.Clamp(
            AiNodeParams.IntParam(macro, "maxConcurrency") ?? Math.Max(1, _options.MaxConcurrentNodes), 1, 32);
        using var throttle = new SemaphoreSlim(concurrency, concurrency);

        // 合并基线：所有项克隆自同一画布，期间主画布不被并发改动；token 以输出对落账，不再走增量口径。
        var itemCanvases = new AiCanvasState?[items.Count];
        var itemOutcomes = new PassOutcome[items.Count];
        var tasks = new List<Task>(items.Count);
        for (var index = 0; index < items.Count; index++)
        {
            if (done.Contains(index))
            {
                continue;
            }

            var captured = index;
            tasks.Add(Task.Run(async () =>
            {
                await throttle.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    var itemCanvas = canvas.Clone();
                    itemCanvas.SetScope(ScopeItemKey, items[captured]);
                    itemCanvas.SetScope(ScopeIndexKey, NumberElement(captured));

                    // 恢复轮：仅挂起项沿用其本轮已完成子节点，其余项整图执行。
                    HashSet<string>? seed = captured == suspendIndex && suspendRoundCompleted is not null
                        ? new HashSet<string>(suspendRoundCompleted, StringComparer.Ordinal)
                        : null;
                    var roundCompleted = seed ?? new HashSet<string>(StringComparer.Ordinal);
                    itemOutcomes[captured] = await RunSubgraphPassAsync(workflow, shape, itemCanvas, request,
                        run, resumePayload, resumeTargetNodeId, observer, ct, roundCompleted).ConfigureAwait(false);
                    itemCanvases[captured] = itemCanvas;
                }
                finally
                {
                    throttle.Release();
                }
            }, ct));
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);

        // 先按输入索引顺序合并本次实际执行的项，保证结果顺序与变量终值确定性；已完成项的输出此前已合并且 token 已入账。
        for (var index = 0; index < items.Count; index++)
        {
            if (itemCanvases[index] is not { } itemCanvas)
            {
                continue;
            }

            // token 已由 RunSubgraphPassAsync 的 SetOutput 计入 itemCanvas，合并时只按输出对落账。
            MergeBranch(canvas, itemCanvas, includeVariables: true);
        }

        // 挂起优先收敛：即使存在已记录的失败项也先保留挂起，待人工处理后再统一收口。
        var suspended = Array.Find(itemOutcomes, outcome => outcome.Suspend is not null);
        if (suspended.Suspend is not null)
        {
            for (var index = 0; index < items.Count; index++)
            {
                if (itemOutcomes[index].Ok)
                {
                    results[index] = itemOutcomes[index].Result;
                }
            }

            var suspendAt = Array.FindIndex(itemOutcomes, outcome => outcome.Suspend is not null);
            // 挂起时其余项均已执行完毕（含可跳过的失败项）：全部计入 done，避免续跑重复副作用。
            var finished = new List<int>(done);
            for (var index = 0; index < items.Count; index++)
            {
                if (index != suspendAt && !finished.Contains(index))
                {
                    finished.Add(index);
                }
            }

            canvas.SetMacroProgress(macro.NodeId, SerializeParallelProgress(new AiParallelProgress(
                items, finished, results, suspendAt, suspended.RoundCompleted.ToList())));
            return new MacroExecution(new AiNodeExecutionData(ParallelSummary(results))
            {
                Suspend = suspended.Suspend
            }, Truncated: false);
        }

        var failed = Array.Find(itemOutcomes, outcome => !outcome.Ok);
        if (failed.FailureCode is not null && failed.FailFast)
        {
            throw new AiWorkflowExecutionException(failed.FailureCode,
                string.IsNullOrEmpty(failed.FailedChildId)
                    ? failed.FailureMessage!
                    : $"并行项 {failed.FailedChildId} 失败：{failed.FailureMessage}");
        }

        for (var index = 0; index < items.Count; index++)
        {
            if (itemOutcomes[index].Ok)
            {
                results[index] = itemOutcomes[index].Result;
            }
        }

        canvas.ClearScope();
        canvas.ClearMacroProgress(macro.NodeId);
        return new MacroExecution(new AiNodeExecutionData(ParallelSummary(results)), Truncated: false);
    }

    /// <summary>
    /// 子图一轮调度：仅在本作用域入边/出边上做入度计数与就绪推进；<paramref name="resumeCompleted"/>
    /// 为本轮已完成子节点集合（恢复轮以挂起前集合为种子，同时持续累积），门选路复用 <see cref="AiBranchGateEvaluator"/> 的产出。
    /// 子节点快速失败原样上抛给宏层；<c>failFast:false</c> 失败记录后负向剪枝，本轮继续执行其余可达节点。
    /// </summary>
    private async Task<PassOutcome> RunSubgraphPassAsync(
        AiCompiledWorkflow workflow,
        SubgraphShape shape,
        AiCanvasState passCanvas,
        AiWorkflowRunRequest request,
        AiWorkflowRunContext run,
        JsonElement? resumePayload,
        string? resumeTargetNodeId,
        IAiRunObserver? observer,
        CancellationToken ct,
        HashSet<string>? resumeCompleted = null)
    {
        // 画布的 CompletedNodes/Outputs 是跨迭代累积的（Loop 单张递进画布），不能直接当作本轮完成集合，
        // 否则恢复轮会把挂起轮尚未执行的节点误判为已完成而整批跳过。
        var roundCompleted = resumeCompleted ?? new HashSet<string>(StringComparer.Ordinal);
        var completed = new HashSet<string>(roundCompleted, StringComparer.Ordinal);

        var remaining = new Dictionary<string, int>(StringComparer.Ordinal);
        var ready = new PriorityQueue<string, int>();
        foreach (var child in shape.Children)
        {
            if (completed.Contains(child.NodeId))
            {
                continue;
            }

            var count = 0;
            foreach (var edge in shape.Incoming[child.NodeId])
            {
                if (!completed.Contains(edge.From))
                {
                    count++;
                }
            }

            remaining[child.NodeId] = count;
            if (count == 0)
            {
                ready.Enqueue(child.NodeId, shape.CursorOf[child.NodeId]);
            }
        }

        while (ready.Count > 0)
        {
            if (BudgetExceeded(passCanvas, request, run.Clock, run.StartedAt))
            {
                throw new AiWorkflowExecutionException(BudgetCode(passCanvas, request, run.Clock, run.StartedAt),
                    "宏内运行预算越限");
            }

            ready.TryDequeue(out var childId, out _);
            if (passCanvas.SkippedNodes.Contains(childId!))
            {
                continue;
            }

            var child = workflow.NodesById[childId!];
            var childResume = resumeTargetNodeId is not null && string.Equals(resumeTargetNodeId, childId,
                StringComparison.Ordinal)
                ? new AiWorkflowRunResume(childId!, resumePayload ?? JsonNull(), passCanvas)
                : null;

            // 宏内子节点带 parentId，不参与顶层延迟流式候选判定，此处传 null。
            var outcome = await RunBranchAsync(workflow, child, shape.CursorOf[childId!], passCanvas, request,
                run, childResume, null, observer, null, ct, suppressFailFast: !shape.FailFast).ConfigureAwait(false);
            if (outcome.Suspend is not null)
            {
                return new PassOutcome(false, null, null, childId, outcome.Suspend, string.Empty,
                    FailFast: false, [.. roundCompleted]);
            }

            if (outcome.FailureCode is not null)
            {
                if (observer is not null && !outcome.FailureNotified
                    && outcome.FailureCode != AiOrchestrationRunCodes.WallClockExceeded)
                {
                    await observer.NodeFailedAsync(child, outcome.FailureCode,
                        outcome.FailureMessage ?? string.Empty, outcome.FailFast, ct).ConfigureAwait(false);
                }

                if (outcome.FailureCode == AiOrchestrationRunCodes.WallClockExceeded)
                {
                    return new PassOutcome(false, outcome.FailureCode, outcome.FailureMessage, childId, null,
                        string.Empty, FailFast: true, [.. roundCompleted]);
                }

                MergeBranch(passCanvas, outcome.Canvas, includeVariables: false);
                passCanvas.AddFailedNode(new AiFailedNode(childId!, outcome.FailureCode,
                    outcome.FailureMessage ?? string.Empty));
                passCanvas.MarkSkipped(childId!);
                if (outcome.FailFast || IsAttention(outcome.FailureCode))
                {
                    return new PassOutcome(false, outcome.FailureCode, outcome.FailureMessage, childId, null,
                        string.Empty, FailFast: true, [.. roundCompleted]);
                }

                // failFast:false：记录在 failedNodes/时间线，剪枝其后继，宏不因此整体失败（最终状态由顶层按失败明细收敛）。
                PruneSubtree(shape, passCanvas, childId!);
                continue;
            }

            MergeBranch(passCanvas, outcome.Canvas, includeVariables: true);
            // 子节点输出必须落进本子图画布：宏摘要（ExitResult）、下游 {{子节点.字段}} 引用、
            // 以及续跑完成集合（Outputs.Keys）都以此为唯一事实来源。
            passCanvas.SetOutput(childId!, ToOutput(outcome.Data!));
            passCanvas.MarkCompleted(childId!);
            completed.Add(childId!);
            roundCompleted.Add(childId!);

            if (AiGateConditions.IsGate(child.Type))
            {
                var matchedId = outcome.Data!.NextNodeId;
                var edge = matchedId is null ? null : FindEdge(shape.Outgoing[childId!], matchedId);
                if (edge is null)
                {
                    var failOnNoMatch = AiNodeParams.BoolParam(child, "failOnNoMatch");
                    if (failOnNoMatch == false)
                    {
                        continue;
                    }

                    const string code = AiOrchestrationRunCodes.ConditionNoMatch;
                    passCanvas.AddFailedNode(new AiFailedNode(childId!, code, "分支门零命中且无默认边"));
                    passCanvas.MarkSkipped(childId!);
                    return new PassOutcome(false, code, "分支门零命中且无默认边", childId, null, string.Empty,
                        FailFast: shape.FailFast && FailFastOf(child), [.. roundCompleted]);
                }

                if (observer is not null)
                {
                    await observer.BranchMatchedAsync(child, edge.To, edge.Condition, ct).ConfigureAwait(false);
                }

                Release(edge.To);
                continue;
            }

            foreach (var edge in shape.Outgoing[childId!])
            {
                Release(edge.To);
            }
        }

        return new PassOutcome(true, null, null, null, null, ExitResult(passCanvas, shape.Exits),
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
                ready.Enqueue(next, shape.CursorOf[next]);
            }
        }
    }

    /// <summary>宏内负向剪枝：把失败节点在子图内的后继标记为跳过，避免其永远不就绪造成本轮空转。</summary>
    private static void PruneSubtree(SubgraphShape shape, AiCanvasState passCanvas, string nodeId)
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

    private static SubgraphShape BuildSubgraphShape(AiCompiledWorkflow workflow, AiCompiledNode macro)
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
            FailFastOf(macro));
    }

    private static async Task<List<JsonElement>> RenderItemsAsync(
        string template, AiCanvasState canvas, AiWorkflowRunContext run, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var renderer = new AiVariableTemplateRenderer(run.Clock);
        var rendered = renderer.Render(template, path => AiCanvasValueResolver.Resolve(canvas, run, path));
        if (rendered.Warnings.Count > 0)
        {
            throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.MacroItemsInvalid,
                $"itemsTemplate 渲染失败：{string.Join("；", rendered.Warnings)}");
        }

        try
        {
            using var document = JsonDocument.Parse(rendered.Text);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.MacroItemsInvalid,
                    "itemsTemplate 渲染结果必须是 JSON 数组");
            }

            var items = new List<JsonElement>(document.RootElement.GetArrayLength());
            foreach (var item in document.RootElement.EnumerateArray())
            {
                items.Add(item.Clone());
            }

            return items;
        }
        catch (JsonException exception)
        {
            throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.MacroItemsInvalid,
                $"itemsTemplate 渲染结果不是合法 JSON：{exception.Message}");
        }
    }

    private static bool EvaluateWhile(string condition, AiCanvasState canvas, AiWorkflowRunContext run)
    {
        var parsed = AiExpressionParser.TryParse(condition, AiWorkflowCompileCodes.ConditionSyntax)
            ?? throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.ConditionEvalFailed,
                $"循环继续条件无法解析：{condition}");

        try
        {
            var evaluator = new AiExpressionEvaluator(run.Clock);
            return AiExpressionEvaluator.IsTruthy(evaluator.Evaluate(parsed,
                path => AiCanvasValueResolver.Resolve(canvas, run, path)));
        }
        catch (AiExpressionException exception)
        {
            throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.ConditionEvalFailed,
                $"{exception.Message}（循环条件：{condition}）");
        }
    }

    private static bool BudgetExceeded(AiCanvasState canvas, AiWorkflowRunRequest request,
        TimeProvider clock, DateTimeOffset startedAt)
        => canvas.UsedNodes >= Math.Max(1, request.BudgetNodes)
           || (request.BudgetTokens > 0 && canvas.InputTokens + canvas.OutputTokens >= request.BudgetTokens)
           || (request.BudgetWallClockSeconds > 0
               && clock.GetUtcNow() - startedAt >= TimeSpan.FromSeconds(request.BudgetWallClockSeconds));

    private static string BudgetCode(AiCanvasState canvas, AiWorkflowRunRequest request,
        TimeProvider clock, DateTimeOffset startedAt)
    {
        if (canvas.UsedNodes >= Math.Max(1, request.BudgetNodes))
        {
            return AiOrchestrationRunCodes.MaxNodesExceeded;
        }

        if (request.BudgetTokens > 0 && canvas.InputTokens + canvas.OutputTokens >= request.BudgetTokens)
        {
            return AiOrchestrationRunCodes.TokenBudgetExceeded;
        }

        return AiOrchestrationRunCodes.WallClockExceeded;
    }

    private static string ExitResult(AiCanvasState passCanvas, IReadOnlyList<AiCompiledNode> exits)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var exit in exits)
        {
            if (!passCanvas.Outputs.TryGetValue(exit.NodeId, out var output))
            {
                continue;
            }

            if (builder.Length > 0)
            {
                builder.AppendLine();
            }

            builder.Append(output.Content);
        }

        return builder.ToString();
    }

    private static AiLoopProgress? RestoreLoopProgress(AiCanvasState canvas, string macroNodeId)
    {
        var raw = canvas.GetMacroProgress(macroNodeId);
        if (raw is not { } element)
        {
            return null;
        }

        var progress = JsonSerializer.Deserialize<AiLoopProgress>(element.GetRawText(), JsonDefaults.Web);
        return progress is null
            ? null
            : progress with
            {
                Results = progress.Results ?? [],
                RoundCompleted = progress.RoundCompleted ?? []
            };
    }

    private static JsonElement SerializeLoopProgress(AiLoopProgress progress)
        => JsonSerializer.SerializeToElement(progress, JsonDefaults.Web);

    private static AiParallelProgress? RestoreParallelProgress(AiCanvasState canvas, string macroNodeId)
    {
        var raw = canvas.GetMacroProgress(macroNodeId);
        if (raw is not { } element)
        {
            return null;
        }

        var progress = JsonSerializer.Deserialize<AiParallelProgress>(element.GetRawText(), JsonDefaults.Web);
        return progress is null
            ? null
            : progress with
            {
                Items = progress.Items ?? [],
                Done = progress.Done ?? [],
                Results = progress.Results ?? [],
                SuspendRoundCompleted = progress.SuspendRoundCompleted ?? []
            };
    }

    private static JsonElement SerializeParallelProgress(AiParallelProgress progress)
        => JsonSerializer.SerializeToElement(progress, JsonDefaults.Web);

    private static List<string> NormalizeResults(List<string>? results, int count)
    {
        var normalized = new List<string>(count);
        for (var index = 0; index < count; index++)
        {
            normalized.Add(results is not null && index < results.Count ? results[index] : string.Empty);
        }

        return normalized;
    }

    private static string MacroSummary(int iterations, bool truncated, List<string> results)
        => JsonSerializer.Serialize(new { iterations, truncated, results }, JsonDefaults.Web);

    private static string ParallelSummary(List<string> results)
        => JsonSerializer.Serialize(new { count = results.Count, results }, JsonDefaults.Web);

    private static JsonElement JsonNull()
    {
        using var document = JsonDocument.Parse("null");
        return document.RootElement.Clone();
    }

    private static JsonElement NumberElement(int value)
        => JsonSerializer.SerializeToElement(value, JsonDefaults.Web);

    /// <summary>节点 failFast 缺省策略：未显式声明 false 即视为快速失败。</summary>
    internal static bool FailFastOf(AiCompiledNode node)
        => node.Params is not { ValueKind: JsonValueKind.Object } value
           || !value.TryGetProperty("failFast", out var property)
           || property.ValueKind != JsonValueKind.False;
}
