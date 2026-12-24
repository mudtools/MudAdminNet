using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Runtime;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes.Basic;

/// <summary>
/// 工具节点：单工具直调，经统一授权/护栏/提案；写动作提案收敛为人工确认挂起（S1-g 续跑）。
/// </summary>
public sealed class ToolNodeHandler : IAiNodeHandler
{
    /// <inheritdoc />
    public string NodeType => AiNodeTypes.Tool;

    /// <inheritdoc />
    public async Task<AiNodeExecutionData> ExecuteAsync(AiNodeExecutionContext context, CancellationToken ct = default)
    {
        var node = context.Node;
        var name = node.StringParam("toolName")
            ?? throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.NodeFailed, "Tool 节点缺少 toolName");

        // 恢复执行：写提案经人工确认后重入本节点；确认结果由提案幂等键承接（FR-B.4）。
        if (context.ResumePayload is { } payload)
        {
            var confirmed = payload.ValueKind == JsonValueKind.Object
                            && payload.TryGetProperty("confirmed", out var flag)
                            && flag.ValueKind == JsonValueKind.True;
            if (!confirmed)
            {
                return new AiNodeExecutionData($"{name} 已被人工驳回，跳过执行");
            }
        }

        var argumentsJson = await context.RenderAsync(node.StringParam("argumentsTemplate") ?? string.Empty, ct)
            .ConfigureAwait(false);

        var result = await context.Run.Ports.Tool.InvokeAsync(
            new AiToolInvokeRequest(context.Call, name, argumentsJson), ct).ConfigureAwait(false);

        var content = AiNodeParams.BoolParam(node, "maskResult") == true
            ? await context.MaskAsync(result.Content, ct).ConfigureAwait(false)
            : result.Content;

        return new AiNodeExecutionData(content, PendingAction: result.PendingAction,
            Suspend: BuildSuspend(context, result.PendingAction));
    }

    private static AiNodeSuspend? BuildSuspend(AiNodeExecutionContext context, AiPendingAction? action)
    {
        if (action is null)
        {
            return null;
        }

        return new AiNodeSuspend(context.Run.RunId, context.Run.RunKey, context.Node.NodeId,
            context.Node.Type, action.ActionKind ?? AiOrchestrationRunCodes.ToolApprovalAction,
            action.DetailsJson, action, [], action.Summary);
    }
}
