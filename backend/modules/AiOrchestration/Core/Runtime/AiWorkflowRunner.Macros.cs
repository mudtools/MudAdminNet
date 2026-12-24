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
        string Result);

    private sealed record SubgraphShape(
        IReadOnlyList<AiCompiledNode> Children,
        IReadOnlyDictionary<string, int> CursorOf,
        IReadOnlyDictionary<string, IReadOnlyList<AiCompiledEdge>> Incoming,
        IReadOnlyDictionary<string, IReadOnlyList<AiCompiledEdge>> Outgoing,
        string EntryId,
        IReadOnlyList<AiCompiledNode> Exits);

    private async Task<InFlightOutcome> RunMacroAsync(
        AiCompiledWorkflow workflow,
        AiCompiledNode node,
        int cursor,
        AiCanvasState branch,
        int baseInputTokens,
        int baseOutputTokens,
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
                return new InFlightOutcome(node, branch, cursor, baseInputTokens, baseOutputTokens,
                    execution.Data, AiOrchestrationRunCodes.LoopMaxIterations, message, FailFast: false, null);
            }

            if (observer is not null)
            {
                await observer.NodeFinishedAsync(node, execution.Data, cursor, ct).ConfigureAwait(false);
            }

            return new InFlightOutcome(node, branch, cursor, baseInputTokens, baseOutputTokens,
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

            return new InFlightOutcome(node, branch, cursor, baseInputTokens, baseOutputTokens, null,
                exception.Code, exception.Message, failFast, null);
        }
        catch (Exception exception)
        {
            if (observer is not null)
            {
                await observer.NodeFailedAsync(node, AiOrchestrationRunCodes.NodeFailed, exception.Message,
                    FailFastOf(node), ct).ConfigureAwait(false);
            }

            return new InFlightOutcome(node, branch, cursor, baseInputTokens, baseOutputTokens, null,
                AiOrchestrationRunCodes.NodeFailed, exception.Message, FailFastOf(node), null);
        }
    }

    /// <summary>
    /// Loop：iterations/itemsTemplate/while 至少其一（编译期已校验）；while 采用 do-while 语义，
    /// 每轮执行完子图后再判继续条件；达 maxIterations 时置 truncated 并由上层收敛 NeedsAttention。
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

        var results = new List<string>();
        var index = 0;
        var truncated = false;
        // 「跳过已完成子节点」只服务于续跑：恢复后的第一轮不得重复已完成的副作用；
        // 该轮走完后后续迭代必须整图重跑，否则循环退化为只执行首轮。
        var resumeSkip = resumeTargetNodeId is not null;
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

            var pass = await RunSubgraphPassAsync(workflow, shape, canvas, request, run, resumePayload,
                resumeTargetNodeId, observer, ct, skipCompleted: resumeSkip).ConfigureAwait(false);
            if (pass.Suspend is not null)
            {
                canvas.ClearScope();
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
            resumeSkip = false;

            if (whileText is not null && !EvaluateWhile(whileText, canvas, run))
            {
                break;
            }

            canvas.ClearScope();
        }

        canvas.ClearScope();
        return new MacroExecution(new AiNodeExecutionData(MacroSummary(index, truncated, results)), truncated);
    }

    /// <summary>
    /// Parallel：itemsTemplate 渲染为 JSON 数组后逐项执行；信号量按 maxConcurrency 限流，
    /// 全部完成后按输入索引顺序受控合并（输出顺序与输入严格对应），任一项失败即整体失败。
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
        var itemsTemplate = macro.StringParam("itemsTemplate")
            ?? throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.MacroItemsInvalid,
                "Parallel 缺少 itemsTemplate");
        var items = await RenderItemsAsync(itemsTemplate, canvas, run, ct).ConfigureAwait(false);

        var concurrency = Math.Clamp(
            AiNodeParams.IntParam(macro, "maxConcurrency") ?? Math.Max(1, _options.MaxConcurrentNodes), 1, 32);
        using var throttle = new SemaphoreSlim(concurrency, concurrency);

        // 合并基线：所有项克隆自同一画布，期间主画布不被并发改动；token 以输出对落账，不再走增量口径。
        var itemCanvases = new AiCanvasState?[items.Count];
        var itemOutcomes = new PassOutcome[items.Count];
        var tasks = new List<Task>(items.Count);
        for (var index = 0; index < items.Count; index++)
        {
            var captured = index;
            tasks.Add(Task.Run(async () =>
            {
                await throttle.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    var itemCanvas = canvas.Clone();
                    itemCanvas.SetScope(ScopeItemKey, items[captured]);
                    itemCanvas.SetScope(ScopeIndexKey, NumberElement(captured));
                    itemOutcomes[captured] = await RunSubgraphPassAsync(workflow, shape, itemCanvas, request,
                        run, resumePayload, resumeTargetNodeId, observer, ct,
                        skipCompleted: resumeTargetNodeId is not null).ConfigureAwait(false);
                    itemCanvases[captured] = itemCanvas;
                }
                finally
                {
                    throttle.Release();
                }
            }, ct));
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);

        // 先按输入索引顺序合并成功项，保证结果顺序与变量终值确定性。
        for (var index = 0; index < items.Count; index++)
        {
            var outcome = itemOutcomes[index];
            if (outcome.Ok && itemCanvases[index] is { } itemCanvas)
            {
                // token 已由 RunSubgraphPassAsync 的 SetOutput 计入 itemCanvas，合并时只按输出对落账。
                MergeBranch(canvas, itemCanvas, canvas.InputTokens, canvas.OutputTokens,
                    includeVariables: true, countTokenDelta: false);
            }
        }

        canvas.ClearScope();

        var suspended = Array.Find(itemOutcomes, outcome => outcome.Suspend is not null);
        if (suspended.Suspend is not null)
        {
            var results = CollectResults(itemCanvases, shape.Exits);
            return new MacroExecution(new AiNodeExecutionData(ParallelSummary(results))
            {
                Suspend = suspended.Suspend
            }, Truncated: false);
        }

        var failed = Array.Find(itemOutcomes, outcome => !outcome.Ok);
        if (failed.FailureCode is not null)
        {
            throw new AiWorkflowExecutionException(failed.FailureCode,
                string.IsNullOrEmpty(failed.FailedChildId)
                    ? failed.FailureMessage!
                    : $"并行项 {failed.FailedChildId} 失败：{failed.FailureMessage}");
        }

        var ordered = CollectResults(itemCanvases, shape.Exits);
        return new MacroExecution(new AiNodeExecutionData(ParallelSummary(ordered)), Truncated: false);
    }

    /// <summary>
    /// 子图一轮调度：仅在本作用域入边/出边上做入度计数与就绪推进；已完成的子节点跳过（续跑续算），
    /// 子节点失败/挂起原样上抛给宏层收敛；门选路复用 <see cref="AiBranchGateEvaluator"/> 的产出。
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
        bool skipCompleted = false)
    {
        // 已完成集合只在续跑时生效（避免重复副作用）；正常迭代每轮都整图执行。
        var completed = new HashSet<string>(StringComparer.Ordinal);
        if (skipCompleted)
        {
            foreach (var nodeId in passCanvas.CompletedNodes)
            {
                completed.Add(nodeId);
            }

            foreach (var nodeId in passCanvas.Outputs.Keys)
            {
                completed.Add(nodeId);
            }
        }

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
            if (BudgetExceeded(passCanvas, request))
            {
                throw new AiWorkflowExecutionException(BudgetCode(passCanvas, request),
                    "宏内运行预算越限");
            }

            ready.TryDequeue(out var childId, out _);
            var child = workflow.NodesById[childId!];
            var childResume = resumeTargetNodeId is not null && string.Equals(resumeTargetNodeId, childId,
                StringComparison.Ordinal)
                ? new AiWorkflowRunResume(childId!, resumePayload ?? JsonNull(), passCanvas)
                : null;

            // 宏内子节点带 parentId，不参与顶层延迟流式候选判定，此处传 null。
            var outcome = await RunBranchAsync(workflow, child, shape.CursorOf[childId!], passCanvas, request,
                run, childResume, null, observer, null, ct).ConfigureAwait(false);
            if (outcome.Suspend is not null)
            {
                return new PassOutcome(false, null, null, childId, outcome.Suspend, string.Empty);
            }

            if (outcome.FailureCode is not null)
            {
                MergeBranch(passCanvas, outcome.Canvas, outcome.BaseInputTokens, outcome.BaseOutputTokens,
                    includeVariables: false);
                passCanvas.AddFailedNode(new AiFailedNode(childId!, outcome.FailureCode,
                    outcome.FailureMessage ?? string.Empty));
                passCanvas.MarkSkipped(childId!);
                return new PassOutcome(false, outcome.FailureCode, outcome.FailureMessage, childId, null,
                    string.Empty);
            }

            MergeBranch(passCanvas, outcome.Canvas, outcome.BaseInputTokens, outcome.BaseOutputTokens,
                includeVariables: true);
            // 子节点输出必须落进本子图画布：宏摘要（ExitResult）、下游 {{子节点.字段}} 引用、
            // 以及续跑完成集合（Outputs.Keys）都以此为唯一事实来源。
            passCanvas.SetOutput(childId!, ToOutput(outcome.Data!));
            passCanvas.MarkCompleted(childId!);
            completed.Add(childId!);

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
                    return new PassOutcome(false, code, "分支门零命中且无默认边", childId, null, string.Empty);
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

        return new PassOutcome(true, null, null, null, null, ExitResult(passCanvas, shape.Exits));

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

        return new SubgraphShape(children, cursorOf, incoming, outgoing, entries[0].NodeId, exits);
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

    private static bool BudgetExceeded(AiCanvasState canvas, AiWorkflowRunRequest request)
        => canvas.UsedNodes >= Math.Max(1, request.BudgetNodes)
           || (request.BudgetTokens > 0 && canvas.InputTokens + canvas.OutputTokens >= request.BudgetTokens);

    private static string BudgetCode(AiCanvasState canvas, AiWorkflowRunRequest request)
        => canvas.UsedNodes >= Math.Max(1, request.BudgetNodes)
            ? AiOrchestrationRunCodes.MaxNodesExceeded
            : AiOrchestrationRunCodes.TokenBudgetExceeded;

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

    private static List<string> CollectResults(
        AiCanvasState?[] itemCanvases, IReadOnlyList<AiCompiledNode> exits)
    {
        var results = new List<string>(itemCanvases.Length);
        foreach (var itemCanvas in itemCanvases)
        {
            results.Add(itemCanvas is null ? string.Empty : ExitResult(itemCanvas, exits));
        }

        return results;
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
