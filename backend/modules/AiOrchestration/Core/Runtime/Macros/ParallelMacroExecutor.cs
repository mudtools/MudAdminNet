using System.Text.Json;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components.Nodes;
using MudAdmin.Modules.AiOrchestration.Runtime.Scheduling;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Macros;

/// <summary>
/// Parallel 宏：itemsTemplate 渲染为 JSON 数组后逐项执行；信号量按 maxConcurrency 限流，
/// 全部完成后按输入索引顺序受控合并（输出顺序与输入严格对应），任一项快速失败即整体失败。
/// 条目、已完成项与逐项结果随画布落检查点；续跑跳过已完成项（避免重复副作用），仅未完成项继续。
/// </summary>
internal sealed class ParallelMacroExecutor(AiOrchestrationOptions options) : AiMacroExecutorBase(options)
{
    public override string NodeType => AiNodeTypes.Parallel;

    protected override async Task<MacroExecution> ExecuteCoreAsync(MacroContext context)
    {
        var macro = context.Execution.Node;
        var canvas = context.Execution.Canvas;
        var progress = AiMacroRuntime.RestoreParallelProgress(canvas, macro.NodeId);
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
            items = await AiMacroRuntime.RenderItemsAsync(itemsTemplate, canvas, context.Execution.Run,
                context.Execution.Ct).ConfigureAwait(false);
        }

        var done = progress?.Done ?? [];
        var results = AiMacroRuntime.NormalizeResults(progress?.Results, items.Count);
        var suspendIndex = progress?.SuspendIndex;
        var suspendRoundCompleted = progress?.SuspendRoundCompleted;

        var concurrency = Math.Clamp(
            AiNodeParams.IntParam(macro, "maxConcurrency") ?? Math.Max(1, Options.MaxConcurrentNodes), 1, 32);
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
                await throttle.WaitAsync(context.Execution.Ct).ConfigureAwait(false);
                try
                {
                    var itemCanvas = canvas.Clone();
                    itemCanvas.SetScope(AiMacroRuntime.ScopeItemKey, items[captured]);
                    itemCanvas.SetScope(AiMacroRuntime.ScopeIndexKey, AiWorkflowRunSupport.NumberElement(captured));

                    // 恢复轮：仅挂起项沿用其本轮已完成子节点，其余项整图执行。
                    HashSet<string>? seed = captured == suspendIndex && suspendRoundCompleted is not null
                        ? new HashSet<string>(suspendRoundCompleted, StringComparer.Ordinal)
                        : null;
                    var roundCompleted = seed ?? new HashSet<string>(StringComparer.Ordinal);
                    itemOutcomes[captured] = await AiMacroSubgraph.RunPassAsync(context, itemCanvas, roundCompleted)
                        .ConfigureAwait(false);
                    itemCanvases[captured] = itemCanvas;
                }
                finally
                {
                    throttle.Release();
                }
            }, context.Execution.Ct));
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
            AiWorkflowRunSupport.MergeBranch(canvas, itemCanvas, includeVariables: true);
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

            canvas.SetMacroProgress(macro.NodeId, AiMacroRuntime.SerializeParallelProgress(
                new AiMacroRuntime.AiParallelProgress(items, finished, results, suspendAt, suspended.RoundCompleted.ToList())));
            return new MacroExecution(new AiNodeExecutionData(AiMacroRuntime.ParallelSummary(results))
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
        return new MacroExecution(new AiNodeExecutionData(AiMacroRuntime.ParallelSummary(results)), Truncated: false);
    }
}
