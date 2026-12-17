using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Ai.Chat.Turns;

/// <summary>
/// 智能体构造（MAF 围栏）：指令、工具与采样参数一律取自发布快照与本轮生效值。
/// 返回 <see cref="AIAgent"/> 抽象，避免 <see cref="ChatClientAgent"/> 扩散到引擎。
/// </summary>
internal sealed class AiAgentFactory(
    IAiChatClientProvider clientProvider,
    IOptionsMonitor<AiOptions> options,
    ILoggerFactory loggerFactory)
{
    public AIAgent Create(AiModelDescriptor model, IReadOnlyList<AITool> tools, string? instructions)
    {
        var chatClient = clientProvider.GetClient(model);
        return new ChatClientAgent(chatClient, new ChatClientAgentOptions
        {
            Name = "mudadmin-assistant",
            Description = "MudAdmin.Net 系统智能助手",
            ChatOptions = new ChatOptions
            {
                Instructions = string.IsNullOrWhiteSpace(instructions) ? null : instructions,
                Tools = tools.ToList(),
                Temperature = model.Temperature is null ? null : (float)model.Temperature.Value,
                TopP = model.TopP is null ? null : (float)model.TopP.Value,
                MaxOutputTokens = model.MaxOutputTokens,
                Reasoning = AiReasoningOptionsMapper.Build(options.CurrentValue.Reasoning, model)
            }
        }, loggerFactory);
    }
}
