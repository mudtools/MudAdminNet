using System.Text.Json;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Runtime;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes.Basic;

/// <summary>
/// 工具节点：单工具直调，经统一授权/护栏/提案；写动作提案收敛为人工确认挂起（续跑）。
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

        // 恢复执行：写提案经人工确认后重入本节点；确认结果由提案幂等键承接。
        if (context.ResumePayload is { } payload)
        {
            if (!IsConfirmed(payload))
            {
                return new AiNodeExecutionData($"{name} 已被人工驳回，跳过执行");
            }

            var confirmed = await ConfirmProposalAsync(context, ct).ConfigureAwait(false);
            var content = AiNodeParams.BoolParam(node, "maskResult") == true
                ? await context.MaskAsync(confirmed, ct).ConfigureAwait(false)
                : confirmed;
            return new AiNodeExecutionData(content);
        }

        var argumentsJson = await context.RenderAsync(node.StringParam("argumentsTemplate") ?? string.Empty, ct)
            .ConfigureAwait(false);

        var result = await context.Run.Ports.Tool.InvokeAsync(
            new AiToolInvokeRequest(context.Call, name, argumentsJson), ct).ConfigureAwait(false);

        var resultContent = AiNodeParams.BoolParam(node, "maskResult") == true
            ? await context.MaskAsync(result.Content, ct).ConfigureAwait(false)
            : result.Content;

        return new AiNodeExecutionData(resultContent, PendingAction: result.PendingAction,
            Suspend: BuildSuspend(context, result.PendingAction));
    }

    /// <summary>确认提交判定：<c>confirmed=true</c> 视为通过（与前端待办卡片一致）。</summary>
    private static bool IsConfirmed(JsonElement payload)
        => payload.ValueKind == JsonValueKind.Object
           && payload.TryGetProperty("confirmed", out var flag)
           && flag.ValueKind == JsonValueKind.True;

    /// <summary>按挂起明细中的提案主键执行确认；缺少提案明细视为恢复数据不完整。</summary>
    private static async Task<string> ConfirmProposalAsync(AiNodeExecutionContext context, CancellationToken ct)
    {
        // 优先取续跑上下文中的挂起明细：画布待办在调度器开跑前已清空，仅凭画布会丢提案主键。
        var proposalId = context.Run.ResumeSuspend?.PendingAction?.Id
            ?? context.Canvas.PendingSuspend?.PendingAction?.Id ?? 0;
        if (proposalId <= 0)
        {
            throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.NodeFailed,
                "恢复确认缺少可执行的提案明细");
        }

        var result = await context.Run.Ports.Tool.ConfirmAsync(proposalId, context.Call, ct).ConfigureAwait(false);
        return result.Content;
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
