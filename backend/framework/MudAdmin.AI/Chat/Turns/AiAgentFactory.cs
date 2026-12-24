using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.AI.Chat.Turns;

/// <summary>
/// 智能体构造（MAF 围栏）：指令、工具与采样参数一律取自发布快照与本轮生效值。
/// 返回 <see cref="AIAgent"/> 抽象，避免 <see cref="ChatClientAgent"/> 扩散到引擎。
/// </summary>
internal sealed class AiAgentFactory(
    IAiChatClientProvider clientProvider,
    IOptionsMonitor<AiOptions> options,
    ILoggerFactory loggerFactory)
{
    public AIAgent Create(AiModelDescriptor model, IReadOnlyList<AITool> tools, string? instructions,
        AiAgentModelParameters? parameters = null, ChatResponseFormat? responseFormat = null)
    {
        // 节点采样参数覆盖模型资产默认值：仅本次构造生效，不写回注册表快照
        if (parameters is not null)
        {
            model = model with
            {
                Temperature = parameters.Temperature ?? model.Temperature,
                TopP = parameters.TopP ?? model.TopP,
                MaxOutputTokens = parameters.MaxOutputTokens ?? model.MaxOutputTokens,
                ReasoningEffort = parameters.ReasoningEffort ?? model.ReasoningEffort,
                ReasoningOutput = parameters.ReasoningOutput ?? model.ReasoningOutput
            };
        }

        var chatClient = clientProvider.GetClient(model);
        // 推理档位启用时上游不接受温度与 TopP，构造参数阶段直接忽略，避免请求期被拒
        var reasoning = AiReasoningOptionsMapper.Build(options.CurrentValue.Reasoning, model);
        var useSampling = reasoning is null;
        return new ChatClientAgent(chatClient, new ChatClientAgentOptions
        {
            Name = "mudadmin-assistant",
            Description = "MudAdmin.Net 系统智能助手",
            ChatOptions = new ChatOptions
            {
                Instructions = string.IsNullOrWhiteSpace(instructions) ? null : instructions,
                Tools = tools.ToList(),
                Temperature = useSampling && model.Temperature is { } temperature ? (float)temperature : null,
                TopP = useSampling && model.TopP is { } topP ? (float)topP : null,
                MaxOutputTokens = model.MaxOutputTokens,
                Reasoning = reasoning,
                ResponseFormat = responseFormat
            }
        }, loggerFactory);
    }
}
