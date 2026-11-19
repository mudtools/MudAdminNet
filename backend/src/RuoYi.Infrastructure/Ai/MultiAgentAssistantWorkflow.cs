using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

using RuoYi.SharedKernel.Options;

namespace RuoYi.Infrastructure.Ai;

/// <summary>
/// 多智能体助手（MAF Workflows，docs §5.8）：
/// 顺序编排「规划 Agent → 回答 Agent」——规划 Agent 把用户问题提炼为一句任务描述（无工具），
/// 回答 Agent 带全部工具（本地 AIFunction + 外部 MCP）给出最终答复。
/// 通过 <c>Workflow.AsAIAgent</c> 暴露为标准 <see cref="AIAgent"/>，与非工作流模式共用
/// 会话快照、流式下发与工具集，业务层不需要区分两种模式。
/// </summary>
public static class MultiAgentAssistantWorkflow
{
    /// <summary>规划 Agent 名称</summary>
    public const string PlannerName = "planner";

    /// <summary>回答 Agent 名称</summary>
    public const string AnswererName = "answerer";

    /// <summary>工作流 Agent 的 id（用于日志/追踪）</summary>
    public const string WorkflowAgentId = "ruoyi-multi-agent";

    /// <summary>构建工作流 Agent，并返回最终回答 Agent 的 id（流式过滤用）</summary>
    public static (AIAgent Agent, string AnswerAgentId) Create(IChatClient chatClient, AiOptions settings,
        IReadOnlyList<AITool> tools, ILoggerFactory loggerFactory)
    {
        var planner = new ChatClientAgent(chatClient, new ChatClientAgentOptions
        {
            Name = PlannerName,
            Description = "任务规划：把问题提炼为一句可执行描述",
            ChatOptions = new ChatOptions
            {
                Instructions = settings.PlannerPrompt,
                // 规划阶段不挂工具：避免模型在"提炼"时直接执行副作用
                Tools = [],
            }
        }, loggerFactory);

        var answerer = new ChatClientAgent(chatClient, new ChatClientAgentOptions
        {
            Name = AnswererName,
            Description = "最终回答：带工具作答",
            ChatOptions = new ChatOptions
            {
                Instructions = string.IsNullOrWhiteSpace(settings.SystemPrompt) ? null : settings.SystemPrompt,
                Tools = tools.ToList(),
            }
        }, loggerFactory);

        var workflow = new SequentialWorkflowBuilder(planner, answerer).Build();
        var agent = workflow.AsAIAgent(
            id: WorkflowAgentId,
            name: "ruoyi-assistant",
            description: "若依系统智能助手（规划 → 回答）");

        return (agent, answerer.Id);
    }
}
