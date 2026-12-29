using System.Text.Json;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components.Nodes;
using MudAdmin.Modules.AiOrchestration.Runtime.Scheduling;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Macros;

/// <summary>
/// Loop 宏：iterations/itemsTemplate/while 至少其一（编译期已校验）；while 采用 do-while 语义，
/// 每轮执行完子图后再判继续条件；达 maxIterations 时置 truncated 并由上层收敛 NeedsAttention。
/// 迭代进度（下一轮索引 + 已完成轮结果 + 本轮已完成子节点）随画布落检查点，挂起恢复后从挂起轮继续。
/// </summary>
internal sealed class LoopMacroExecutor(AiOrchestrationOptions options) : AiMacroExecutorBase(options)
{
    public override string NodeType => AiNodeTypes.Loop;

    protected override async Task<MacroExecution> ExecuteCoreAsync(MacroContext context)
    {
        var macro = context.Execution.Node;
        var canvas = context.Execution.Canvas;
        var configuredMax = Math.Max(1, Options.MaxLoopIterations);
        var max = Math.Min(AiNodeParams.IntParam(macro, "maxIterations") ?? configuredMax, configuredMax);
        var fixedIterations = AiNodeParams.IntParam(macro, "iterations");
        var whileText = macro.StringParam("while");

        List<JsonElement>? items = null;
        var itemsTemplate = macro.StringParam("itemsTemplate");
        if (!string.IsNullOrEmpty(itemsTemplate))
        {
            items = await AiMacroRuntime.RenderItemsAsync(itemsTemplate, canvas, context.Execution.Run,
                context.Execution.Ct).ConfigureAwait(false);
        }

        // 续跑：进度由检查点画布带回，索引即挂起轮（下一轮待执行），结果只含此前已完成的迭代。
        var progress = AiMacroRuntime.RestoreLoopProgress(canvas, macro.NodeId);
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

            canvas.SetScope(AiMacroRuntime.ScopeItemKey, items is not null ? items[index] : AiWorkflowRunSupport.JsonNull());
            canvas.SetScope(AiMacroRuntime.ScopeIndexKey, AiWorkflowRunSupport.NumberElement(index));

            // 仅恢复后的首轮沿用挂起前的本轮完成集合；其后各轮整图重跑（do-while 语义）。
            var roundCompleted = roundCompletedSeed is null
                ? new HashSet<string>(StringComparer.Ordinal)
                : new HashSet<string>(roundCompletedSeed, StringComparer.Ordinal);
            roundCompletedSeed = null;

            var pass = await AiMacroSubgraph.RunPassAsync(context, canvas, roundCompleted).ConfigureAwait(false);
            if (pass.Suspend is not null)
            {
                // 作用域保留：恢复仍在同一轮内继续；进度落画布，随宏节点检查点持久化。
                canvas.SetMacroProgress(macro.NodeId,
                    AiMacroRuntime.SerializeLoopProgress(new AiMacroRuntime.AiLoopProgress(index, results, roundCompleted.ToList())));
                return new MacroExecution(new AiNodeExecutionData(AiMacroRuntime.MacroSummary(index, truncated, results))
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

            if (whileText is not null && !AiMacroRuntime.EvaluateWhile(whileText, canvas, context.Execution.Run))
            {
                break;
            }

            canvas.ClearScope();
        }

        canvas.ClearScope();
        canvas.ClearMacroProgress(macro.NodeId);
        return new MacroExecution(new AiNodeExecutionData(AiMacroRuntime.MacroSummary(index, truncated, results)), truncated);
    }
}
