using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Runtime;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes.Basic;

/// <summary>
/// Agent 节点：多轮 ReAct 智能体，工具/子智能体/MCP 均经节点端口复用既有工具源与提案机制；
/// 出现写动作提案时返回挂起数据，由调度器收敛为 WaitingForUser（S1-g 续跑）。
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
            systemInstruction, chat, tools, null, maxTurns, allowWriteTools);

        try
        {
            if (context.AllowStreaming)
            {
                return await RunStreamAsync(context, ports, lease, agentRequest, ct).ConfigureAwait(false);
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

    /// <summary>
    /// 延迟流式（FR-G.1）：增量帧实时转发，正文就地聚合；只有完整收束后才返回节点结果，
    /// 检查点因此只在流成功后写入。消费端取消会沿迭代器上抛，按「不落检查点」收口。
    /// </summary>
    private static async Task<AiNodeExecutionData> RunStreamAsync(AiNodeExecutionContext context,
        AiNodePorts ports, AiNodeQuotaLease lease, AiNodeAgentRequest agentRequest, CancellationToken ct)
    {
        var answer = new System.Text.StringBuilder();
        var inputTokens = 0;
        var outputTokens = 0;

        await foreach (var frame in ports.Agent.RunStreamAsync(agentRequest, ct).ConfigureAwait(false))
        {
            await context.ForwardAsync(frame, ct).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(frame.Delta))
            {
                answer.Append(frame.Delta);
            }

            if (frame.Usage is { } usage)
            {
                inputTokens = usage.InputTokens;
                outputTokens = usage.OutputTokens;
            }
        }

        await ports.Quota.CommitAsync(lease, Math.Max(0, outputTokens), ct).ConfigureAwait(false);
        return new AiNodeExecutionData(answer.ToString(), agentRequest.ModelKey, inputTokens, outputTokens);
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
