using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Runtime;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes.Basic;

    /// <summary>
/// Agent 节点：多轮 ReAct 智能体，工具/子智能体/MCP 均经节点端口复用既有工具源与提案机制；
/// 出现写动作提案时返回挂起数据，由调度器收敛为 WaitingForUser（续跑）。
/// </summary>
public sealed class AgentNodeHandler : IAiNodeHandler
{
    /// <inheritdoc />
    public string NodeType => AiNodeTypes.Agent;

    /// <inheritdoc />
    public async Task<AiNodeExecutionData> ExecuteAsync(AiNodeExecutionContext context, CancellationToken ct = default)
    {
        var node = context.Node;
        var ports = context.Run.Ports;
        var modelKey = node.StringParam("modelKey")
            ?? throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.NodeFailed, "Agent 节点缺少 modelKey");

        // 恢复执行：挂起必由写动作提案引起（BuildSuspend 仅此时产生），确认后按提案主键幂等执行一次；
        // 重放多轮 ReAct 会二次生成提案并重复工具副作用，禁止。
        if (context.ResumePayload is { } payload)
        {
            if (!IsConfirmed(payload))
            {
                return new AiNodeExecutionData("智能体内写动作已被人工驳回，跳过执行");
            }

            // 优先取续跑上下文中的挂起明细：画布待办在调度器开跑前已清空，仅凭画布会丢提案主键。
            var proposalId = context.Run.ResumeSuspend?.PendingAction?.Id
                ?? context.Canvas.PendingSuspend?.PendingAction?.Id ?? 0;
            if (proposalId <= 0)
            {
                throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.NodeFailed,
                    "恢复确认缺少可执行的提案明细");
            }

            var confirmed = await ports.Tool.ConfirmAsync(proposalId, context.Call, ct).ConfigureAwait(false);
            return new AiNodeExecutionData(confirmed.Content);
        }

        var systemInstruction = await context.RenderAsync(node.StringParam("systemInstruction"), ct)
            .ConfigureAwait(false);
        var userText = await context.RenderAsync(node.StringParam("userTemplate") ?? context.Query, ct)
            .ConfigureAwait(false);

        var messages = context.BuildHistory(node.IntParam("historyWindow") ?? 0);
        var chat = new List<AiNodeChatMessage>(messages.Count + 1) { new("user", userText) };

        var tools = AiNodeParams.StringArrayParam(node, "toolNames") is { Count: > 0 } names
            ? names.Select(static name => new AiNodeToolSpec(name)).ToList()
            : [];
        var maxTurns = Math.Max(1, node.IntParam("maxTurns") ?? 10);
        var allowWriteTools = AiNodeParams.BoolParam(node, "allowWriteTools") == true;

        var estimated = AiNodeExecutionContext.EstimateInputTokens(
            systemInstruction.Length + userText.Length + messages.Sum(static message => message.Content.Length));
        var lease = await ports.Quota.ReserveAsync(new AiNodeQuotaRequest(context.Call, modelKey,
            estimated, 4096), ct).ConfigureAwait(false);
        if (lease is null)
        {
            throw new AiWorkflowExecutionException(AiChatErrorCodes.QuotaExceeded, $"模型 {modelKey} 配额不足");
        }

        var agentRequest = new AiNodeAgentRequest(context.Call, modelKey,
            systemInstruction, chat, tools, AiNodeModelParameters.Read(node), maxTurns, allowWriteTools,
            ToolMode: AiNodeToolModes.Normalize(node.StringParam("toolMode")),
            SubAgentIds: AiNodeParams.LongArrayParam(node, "subAgentIds"),
            McpServerIds: AiNodeParams.LongArrayParam(node, "mcpServerIds"));

        try
        {
            if (context.AllowStreaming)
            {
                return await AiNodeStreamPump.PumpAsync(context, ports, lease, agentRequest.ModelKey, estimated,
                    ports.Agent.RunStreamAsync(agentRequest, ct), ct).ConfigureAwait(false);
            }

            var result = await ports.Agent.RunAsync(agentRequest, ct).ConfigureAwait(false);

            await ports.Quota.CommitAsync(lease, Math.Max(0, result.OutputTokens), ct).ConfigureAwait(false);

            return new AiNodeExecutionData(result.Content, result.ModelKey, result.InputTokens,
                result.OutputTokens, PendingAction: result.PendingAction, BudgetExceeded: result.BudgetExceeded,
                Suspend: BuildSuspend(context, result.PendingAction));
        }
        catch
        {
            await ports.Quota.ReleaseAsync(lease, ct).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>确认提交判定：<c>confirmed=true</c> 视为通过（与前端待办卡片一致）。</summary>
    private static bool IsConfirmed(JsonElement payload)
        => payload.ValueKind == JsonValueKind.Object
           && payload.TryGetProperty("confirmed", out var flag)
           && flag.ValueKind == JsonValueKind.True;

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
