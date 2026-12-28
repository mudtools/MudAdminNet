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
            systemInstruction, chat, tools, BuildParameters(node), maxTurns, allowWriteTools,
            ToolMode: AiNodeToolModes.Normalize(node.StringParam("toolMode")),
            SubAgentIds: AiNodeParams.LongArrayParam(node, "subAgentIds"),
            McpServerIds: AiNodeParams.LongArrayParam(node, "mcpServerIds"));

        try
        {
            if (context.AllowStreaming)
            {
                return await RunStreamAsync(context, ports, lease, agentRequest, estimated, ct).ConfigureAwait(false);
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
    /// 延迟流式：增量帧实时转发，正文就地聚合；只有完整收束后才返回节点结果，
    /// 检查点因此只在流成功后写入。消费端取消会沿迭代器上抛，按「不落检查点」收口。
    /// </summary>
    private static async Task<AiNodeExecutionData> RunStreamAsync(AiNodeExecutionContext context,
        AiNodePorts ports, AiNodeQuotaLease lease, AiNodeAgentRequest agentRequest, int estimatedInputTokens,
        CancellationToken ct)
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

            // 端口只在 done 帧给出本节点累计用量（上游增量的累加结果）；中间帧不参与取值
            if (frame.Done && frame.Usage is { } usage)
            {
                inputTokens = usage.InputTokens;
                outputTokens = usage.OutputTokens;
            }
        }

        // 防御性回退：端口未给出用量时不静默记 0（端口层已告警）
        if (inputTokens == 0 && outputTokens == 0)
        {
            inputTokens = Math.Max(1, estimatedInputTokens);
            outputTokens = AiNodeExecutionContext.EstimateInputTokens(answer.Length);
        }

        await ports.Quota.CommitAsync(lease, Math.Max(0, outputTokens), ct).ConfigureAwait(false);
        return new AiNodeExecutionData(answer.ToString(), agentRequest.ModelKey, inputTokens, outputTokens);
    }

    /// <summary>采样与推理参数：与 LLM 节点同口径，未配置时返回 null 交由模型默认值。</summary>
    private static AiAgentModelParameters? BuildParameters(AiCompiledNode node)
    {
        var temperature = AiNodeParams.DoubleParam(node, "temperature");
        var topP = AiNodeParams.DoubleParam(node, "topP");
        var maxOutputTokens = node.IntParam("maxOutputTokens");
        var reasoningEffort = node.StringParam("reasoningEffort");
        var reasoningOutput = node.StringParam("reasoningOutput");

        if (temperature is null && topP is null && maxOutputTokens is null
            && reasoningEffort is null && reasoningOutput is null)
        {
            return null;
        }

        return new AiAgentModelParameters(temperature, topP, maxOutputTokens, reasoningEffort, reasoningOutput);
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
