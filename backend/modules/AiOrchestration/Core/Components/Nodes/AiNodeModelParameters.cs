using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Compile;

namespace MudAdmin.Modules.AiOrchestration.Components.Nodes;

/// <summary>
/// 节点采样/推理参数读取单点：LLM 与 Agent 节点共用同一口径，未配置时返回 null 交由模型默认值。
/// </summary>
internal static class AiNodeModelParameters
{
    public static AiAgentModelParameters? Read(AiCompiledNode node)
    {
        var temperature = AiNodeParams.DoubleParam(node, "temperature");
        var topP = AiNodeParams.DoubleParam(node, "topP");
        var maxOutputTokens = AiNodeParams.IntParam(node, "maxOutputTokens");
        var reasoningEffort = AiNodeParams.StringParam(node, "reasoningEffort");
        var reasoningOutput = AiNodeParams.StringParam(node, "reasoningOutput");

        if (temperature is null && topP is null && maxOutputTokens is null
            && reasoningEffort is null && reasoningOutput is null)
        {
            return null;
        }

        return new AiAgentModelParameters(temperature, topP, maxOutputTokens, reasoningEffort, reasoningOutput);
    }
}
