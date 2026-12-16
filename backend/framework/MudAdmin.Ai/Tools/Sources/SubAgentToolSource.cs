using System.Diagnostics;

using Microsoft.Extensions.AI;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;

namespace MudAdmin.Ai.Tools;

/// <summary>
/// 子智能体工具来源：授权页按当前端全量列出已发布智能体；运行期按父快照声明的子智能体清单挂载。
/// invoker/context 缺失（如授权页）时用占位函数承载描述符，不做真实调用；需角色授权且不进 MCP。
/// </summary>
internal sealed class SubAgentToolSource(
    IAiAgentRuntimeReader agentRuntimeReader,
    ICurrentClientDomain clientDomain) : IAiToolSource
{
    public string Key => "sub-agent";

    public async Task<IReadOnlyList<AiToolFunction>> GetFunctionsAsync(AiToolSourceContext context,
        CancellationToken ct)
    {
        var agents = context.SubAgents;
        if (agents.Count == 0 && context.IncludeAllSubAgents)
        {
            var domain = await clientDomain.GetDomainAsync(ct);
            agents = await agentRuntimeReader.ListPublishedAsync(domain, ct);
        }

        if (agents.Count == 0)
        {
            return [];
        }

        var selectedNames = context.Skills?.ToolNames is { Count: > 0 }
            ? context.Skills.ToolNames.ToHashSet(StringComparer.Ordinal)
            : null;

        var items = new List<AiToolFunction>();
        foreach (var subAgent in agents)
        {
            var toolName = AiToolCatalog.AgentToolName(subAgent.AgentId);
            if (selectedNames is not null && !selectedNames.Contains(toolName))
            {
                continue;
            }

            var description = BuildDescription(subAgent);
            AIFunction function = context.SubAgentInvoker is not null && context.SubContext is not null
                ? AIFunctionFactory.Create(
                    (Func<string, CancellationToken, Task<string>>)(async (input, callCt) =>
                    {
                        var startedAt = Stopwatch.GetTimestamp();
                        var result = await context.SubAgentInvoker.InvokeAsync(subAgent, input,
                            context.SubContext.ThreadIdFor(subAgent.AgentId), context.SubContext, callCt)
                            .ConfigureAwait(false);
                        // 展示信息入队：流式客户端在 tool_result 帧出队并下发
                        context.SubContext.EnqueueInvocation(new AiSubAgentCallInfo(subAgent.Name,
                            Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds,
                            result.InputTokens, result.OutputTokens));
                        return result.Text;
                    }),
                    toolName, description)
                : AIFunctionFactory.Create((Func<string>)(() => string.Empty), toolName, description);

            items.Add(new AiToolFunction(
                AiToolDescriptors.Agent(subAgent.AgentId, subAgent.Name, description), function));
        }

        return items;
    }

    private static string BuildDescription(AiPublishedAgent subAgent)
    {
        var intro = Summarize(subAgent.Description) ?? Summarize(subAgent.Config.Basic?.OpenScript);
        var suffix = string.IsNullOrWhiteSpace(intro) ? "无额外说明" : intro;
        return $"调用子智能体「{subAgent.Name}」处理专项任务：{suffix}。输入为其任务描述，返回该子智能体的最终答复。";
    }

    private static string? Summarize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        var firstLine = text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)[0];
        return firstLine.Length <= 80 ? firstLine : firstLine[..80] + "…";
    }
}
