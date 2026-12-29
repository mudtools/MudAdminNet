using System.Text.Json;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Dsl;
using MudAdmin.Modules.AiOrchestration.Expressions;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiOrchestration.Runtime.Macros;

/// <summary>
/// 宏执行共享运行时：作用域键、itemsTemplate 渲染、while 条件求值、出口摘要与进度快照序列化。
/// Loop/Parallel 共用同一份口径，避免迭代语义出现第二套实现。
/// </summary>
internal static class AiMacroRuntime
{
    public const string ScopeItemKey = "item";
    public const string ScopeIndexKey = "index";

    /// <summary>Loop 宏进度快照：下一轮索引、已完成轮结果、本轮已完成子节点（恢复时跳过用）。</summary>
    internal sealed record AiLoopProgress(int Index, List<string> Results, List<string> RoundCompleted);

    /// <summary>Parallel 宏进度快照：条目、已完成项索引、逐项结果与挂起项的本轮已完成子节点。</summary>
    internal sealed record AiParallelProgress(
        List<JsonElement> Items,
        List<int> Done,
        List<string> Results,
        int? SuspendIndex,
        List<string>? SuspendRoundCompleted);

    /// <summary>渲染 itemsTemplate 为 JSON 数组；渲染告警或非数组结果按 MACRO_ITEMS_INVALID 收敛。</summary>
    public static async Task<List<JsonElement>> RenderItemsAsync(string template, AiCanvasState canvas,
        AiWorkflowRunContext run, CancellationToken ct)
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

    /// <summary>Loop while 继续条件求值；编译期已校验语法，运行期失败按 CONDITION_EVAL_FAILED 收敛。</summary>
    public static bool EvaluateWhile(string condition, AiCanvasState canvas, AiWorkflowRunContext run)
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

    /// <summary>宏出口摘要：按编译游标顺序拼接各出口内容。</summary>
    public static string ExitResult(AiCanvasState passCanvas, IReadOnlyList<AiCompiledNode> exits)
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

    public static AiLoopProgress? RestoreLoopProgress(AiCanvasState canvas, string macroNodeId)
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

    public static JsonElement SerializeLoopProgress(AiLoopProgress progress)
        => JsonSerializer.SerializeToElement(progress, JsonDefaults.Web);

    public static AiParallelProgress? RestoreParallelProgress(AiCanvasState canvas, string macroNodeId)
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

    public static JsonElement SerializeParallelProgress(AiParallelProgress progress)
        => JsonSerializer.SerializeToElement(progress, JsonDefaults.Web);

    /// <summary>把续跑带回的逐项结果对齐到条目数量（缺项补空串，保证结果顺序与输入严格对应）。</summary>
    public static List<string> NormalizeResults(List<string>? results, int count)
    {
        var normalized = new List<string>(count);
        for (var index = 0; index < count; index++)
        {
            normalized.Add(results is not null && index < results.Count ? results[index] : string.Empty);
        }

        return normalized;
    }

    public static string MacroSummary(int iterations, bool truncated, List<string> results)
        => JsonSerializer.Serialize(new { iterations, truncated, results }, JsonDefaults.Web);

    public static string ParallelSummary(List<string> results)
        => JsonSerializer.Serialize(new { count = results.Count, results }, JsonDefaults.Web);
}
