using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Runtime;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes.Basic;

/// <summary>
/// LLM 节点：单次模型调用，走节点端口复用既有模型目录与降级链；
/// 配额按端口三段式预扣/结算/归还，输出统一脱敏（FR-B.3）。
/// </summary>
public sealed class LlmNodeHandler : IAiNodeHandler
{
    /// <inheritdoc />
    public string NodeType => AiNodeTypes.Llm;

    /// <inheritdoc />
    public async Task<AiNodeExecutionData> ExecuteAsync(AiNodeExecutionContext context, CancellationToken ct = default)
    {
        var node = context.Node;
        var ports = context.Run.Ports;
        var modelKey = node.StringParam("modelKey")
            ?? throw new AiWorkflowExecutionException(AiOrchestrationRunCodes.NodeFailed, "LLM 节点缺少 modelKey");

        var systemInstruction = await context.RenderAsync(node.StringParam("systemInstruction"), ct)
            .ConfigureAwait(false);
        var userText = await context.RenderAsync(node.StringParam("userTemplate") ?? context.Query, ct)
            .ConfigureAwait(false);

        var messages = context.BuildHistory(node.IntParam("historyWindow") ?? 0);
        var chat = new List<AiNodeChatMessage>(messages.Count + 1)
        {
            new("user", userText, AiNodeParams.BoolParam(node, "visualAttachments") == true
                ? context.Attachments
                : null),
        };

        var parameters = BuildParameters(node);
        var maxOutputTokens = node.IntParam("maxOutputTokens") ?? 0;
        var structured = AiNodeParams.ObjectJsonParam(node, "structuredOutput");

        var estimated = AiNodeExecutionContext.EstimateInputTokens(
            systemInstruction.Length + userText.Length + messages.Sum(static message => message.Content.Length));
        var lease = await ports.Quota.ReserveAsync(new AiNodeQuotaRequest(context.Call, modelKey,
            estimated, Math.Max(1, maxOutputTokens)), ct).ConfigureAwait(false);
        if (lease is null)
        {
            throw new AiWorkflowExecutionException(AiChatErrorCodes.QuotaExceeded, $"模型 {modelKey} 配额不足");
        }

        var modelRequest = new AiNodeModelRequest(context.Call, modelKey,
            systemInstruction, chat, parameters,
            string.IsNullOrWhiteSpace(structured) ? null : new AiNodeStructuredOutput(structured),
            Math.Max(1, maxOutputTokens));

        try
        {
            if (context.AllowStreaming && string.IsNullOrWhiteSpace(structured))
            {
                return await RunStreamAsync(context, ports, lease, modelRequest, modelKey, ct)
                    .ConfigureAwait(false);
            }

            var result = await ports.Model.InvokeAsync(modelRequest, ct).ConfigureAwait(false);

            await ports.Quota.CommitAsync(lease, Math.Max(0, result.OutputTokens), ct).ConfigureAwait(false);

            return new AiNodeExecutionData(result.Content, result.ModelKey, result.InputTokens,
                result.OutputTokens, BudgetExceeded: result.BudgetExceeded);
        }
        catch
        {
            await ports.Quota.ReleaseAsync(lease, ct).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// 延迟流式（FR-G.1）：结构化输出节点不参与（契约要求收束后解析校验），其余与 Agent 同口径。
    /// </summary>
    private static async Task<AiNodeExecutionData> RunStreamAsync(AiNodeExecutionContext context,
        AiNodePorts ports, AiNodeQuotaLease lease, AiNodeModelRequest modelRequest, string modelKey,
        CancellationToken ct)
    {
        var answer = new System.Text.StringBuilder();
        var inputTokens = 0;
        var outputTokens = 0;

        await foreach (var frame in ports.Model.OpenStreamAsync(modelRequest, ct).ConfigureAwait(false))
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
        return new AiNodeExecutionData(answer.ToString(), modelKey, inputTokens, outputTokens);
    }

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
}
