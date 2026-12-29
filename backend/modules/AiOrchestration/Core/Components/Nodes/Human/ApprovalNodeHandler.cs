using System.Text.Json;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Runtime;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes.Human;

/// <summary>
/// 人工审批挂起：标题 + 摘要模板渲染为待审批内容；恢复时注入结论并放行下游。
/// <para>
/// 写动作的实际执行幂等由工具提案链路承接（确认后按幂等键仅执行一次）；本节点只负责审批结论装配。
/// </para>
/// </summary>
public sealed class ApprovalNodeHandler : IAiNodeHandler
{
    /// <inheritdoc />
    public string NodeType => AiNodeTypes.Approval;

    /// <inheritdoc />
    public async Task<AiNodeExecutionData> ExecuteAsync(AiNodeExecutionContext context,
        CancellationToken ct = default)
    {
        var node = context.Node;
        var title = node.StringParam("title")
            ?? throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.NodeFailed,
                "Approval 节点缺少 title");

        var actionKind = node.StringParam("actionKind") ?? AiOrchestrationRunCodes.ApprovalAction;

        // 恢复执行：注入审批结论后本节点即视为完成，不再二次挂起。
        if (context.ResumePayload is { } payload)
        {
            var approved = IsApproved(payload);
            if (AiNodeParams.BoolParam(node, "requireComment") == true)
            {
                RequireComment(payload);
            }

            foreach (var property in payload.EnumerateObject())
            {
                context.Canvas.SetVariable($"approval:{node.NodeId}:{property.Name}", property.Value.Clone());
            }

            var replyTemplate = node.StringParam("replyTemplate");
            var content = string.IsNullOrEmpty(replyTemplate)
                ? $"{title} 已{(approved ? "批准" : "驳回")}"
                : await context.RenderAsync(replyTemplate, ct).ConfigureAwait(false);
            return new AiNodeExecutionData(content,
                PendingAction: null,
                Terminal: AiNodeParams.BoolParam(node, "terminal") == true);
        }

        var summary = await context.RenderAsync(node.StringParam("summaryTemplate") ?? title, ct)
            .ConfigureAwait(false);
        var requireComment = AiNodeParams.BoolParam(node, "requireComment") == true;

        var pending = new AiPendingAction(0, title, "approval", summary, actionKind);
        var suspend = new AiNodeSuspend(context.Run.RunId, context.Run.RunKey, node.NodeId, node.Type,
            actionKind, null, pending, requireComment ? ["comment"] : [], summary);

        return new AiNodeExecutionData(
            $"{AiOrchestrationRunCodes.ApprovalAction}: {title}",
            PendingAction: pending,
            Terminal: AiNodeParams.BoolParam(node, "terminal") == true,
            Suspend: suspend);
    }

    /// <summary>审批结论判定：<c>approved=true</c> 或 <c>action=approved</c> 视为通过。</summary>
    private static bool IsApproved(JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object)
        {
            throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.UserInputInvalid,
                "审批提交内容必须是 JSON 对象");
        }

        if (payload.TryGetProperty("approved", out var approved)
            && approved.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return approved.GetBoolean();
        }

        return payload.TryGetProperty("action", out var action)
               && string.Equals(action.GetString(), "approved", StringComparison.OrdinalIgnoreCase);
    }

    private static void RequireComment(JsonElement payload)
    {
        if (!payload.TryGetProperty("comment", out var comment)
            || comment.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined
            || string.IsNullOrWhiteSpace(comment.GetString()))
        {
            throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.UserInputInvalid,
                "审批结论必须填写意见：comment");
        }
    }
}
