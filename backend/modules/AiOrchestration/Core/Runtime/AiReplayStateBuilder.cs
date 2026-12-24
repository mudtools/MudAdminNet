using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components.Nodes.Gates;

namespace MudAdmin.Modules.AiOrchestration.Runtime;

/// <summary>
/// 回放状态重建（FR-F.3）：纯函数式地把执行事件折叠为冻结画布。
/// 只消费 <c>node_finished</c> / <c>variable_assigned</c> / <c>error</c> 三类状态事件，
/// 其余细粒度事件（模型/工具摘要）不参与状态重建，避免把摘要误当正文。
/// </summary>
public sealed class AiReplayStateBuilder : IAiReplayStateBuilder
{
    /// <inheritdoc />
    public AiCanvasState BuildFrozen(AiCompiledWorkflow workflow, IReadOnlyList<AiExecutionEventRow> events,
        long throughSeq)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        ArgumentNullException.ThrowIfNull(events);

        var canvas = new AiCanvasState();
        foreach (var row in events.Where(row => row.Seq <= throughSeq)
                     .OrderBy(static row => row.Seq))
        {
            switch (row.EventType)
            {
                case AiExecutionEventTypes.NodeFinished:
                    ApplyNodeFinished(canvas, workflow, row);
                    break;

                case AiExecutionEventTypes.VariableAssigned:
                    ApplyVariableAssigned(canvas, row);
                    break;

                case AiExecutionEventTypes.Error:
                    ApplyError(canvas, row);
                    break;
            }
        }

        return canvas;
    }

    private static void ApplyNodeFinished(AiCanvasState canvas, AiCompiledWorkflow workflow,
        AiExecutionEventRow row)
    {
        if (string.IsNullOrEmpty(row.NodeId)
            || !workflow.NodesById.TryGetValue(row.NodeId, out var node))
        {
            return;
        }

        using var payload = JsonDocument.Parse(row.PayloadJson);
        var root = payload.RootElement;

        var content = root.TryGetProperty("content", out var contentElement)
            ? contentElement.GetString() ?? string.Empty
            : string.Empty;
        var modelKey = root.TryGetProperty("modelKey", out var modelElement) ? modelElement.GetString() : null;
        var inputTokens = root.TryGetProperty("inputTokens", out var inputElement) && inputElement.TryGetInt32(out var input)
            ? input
            : 0;
        var outputTokens = root.TryGetProperty("outputTokens", out var outputElement) && outputElement.TryGetInt32(out var output)
            ? output
            : 0;
        var terminal = root.TryGetProperty("terminal", out var terminalElement) && terminalElement.ValueKind == JsonValueKind.True;
        var nextNodeId = root.TryGetProperty("nextNodeId", out var nextElement) ? nextElement.GetString() : null;

        canvas.SetOutput(node.NodeId, new AiNodeOutput(content, modelKey, inputTokens, outputTokens,
            Terminal: terminal));
        canvas.MarkCompleted(node.NodeId);

        // 分支门的落选分支在重放时必须与原始运行一致地剪枝：否则未完成的两条分支会同时就绪。
        if (!string.IsNullOrEmpty(nextNodeId) && AiGateConditions.IsGate(node.Type)
            && workflow.Outgoing.TryGetValue(node.NodeId, out var outgoing))
        {
            foreach (var edge in outgoing.Where(edge => edge.To != nextNodeId))
            {
                SkipSubtree(canvas, workflow, edge.To);
            }
        }
    }

    private static void ApplyVariableAssigned(AiCanvasState canvas, AiExecutionEventRow row)
    {
        if (string.IsNullOrEmpty(row.NodeId))
        {
            return;
        }

        using var payload = JsonDocument.Parse(row.PayloadJson);
        if (!payload.RootElement.TryGetProperty("assignments", out var assignments)
            || assignments.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var item in assignments.EnumerateArray())
        {
            if (!item.TryGetProperty("name", out var nameElement)
                || nameElement.ValueKind != JsonValueKind.String
                || !item.TryGetProperty("value", out var valueElement))
            {
                continue;
            }

            var name = nameElement.GetString();
            if (!string.IsNullOrEmpty(name))
            {
                canvas.SetVariable(name!, AiCanvasState.JsonElementParse(valueElement.GetRawText()));
            }
        }
    }

    private static void ApplyError(AiCanvasState canvas, AiExecutionEventRow row)
    {
        if (string.IsNullOrEmpty(row.NodeId))
        {
            return;
        }

        using var payload = JsonDocument.Parse(row.PayloadJson);
        var code = payload.RootElement.TryGetProperty("code", out var codeElement)
            ? codeElement.GetString() ?? AiOrchestrationRunCodes.NodeFailed
            : AiOrchestrationRunCodes.NodeFailed;
        var message = payload.RootElement.TryGetProperty("message", out var messageElement)
            ? messageElement.GetString() ?? string.Empty
            : string.Empty;

        // 只记失败、不标记完成或跳过：fork 到该点后允许以新策略重试，而不是被冻结态永久排除。
        canvas.AddFailedNode(new AiFailedNode(row.NodeId, code!, message));
    }

    private static void SkipSubtree(AiCanvasState canvas, AiCompiledWorkflow workflow, string nodeId)
    {
        if (canvas.CompletedNodes.Contains(nodeId) || canvas.SkippedNodes.Contains(nodeId))
        {
            return;
        }

        canvas.MarkSkipped(nodeId);
        if (workflow.Outgoing.TryGetValue(nodeId, out var outgoing))
        {
            foreach (var edge in outgoing)
            {
                SkipSubtree(canvas, workflow, edge.To);
            }
        }
    }
}
