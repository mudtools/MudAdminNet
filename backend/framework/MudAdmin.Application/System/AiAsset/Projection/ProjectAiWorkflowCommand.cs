using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Exceptions;

using MudAdmin.Application.Ai.Ports;
namespace MudAdmin.Application.System;

/// <summary>配置→初始编排图投影（只读计算，不落库）：仅当前草稿/发布配置可用，已有编排图时拒绝覆盖。</summary>
public sealed record ProjectAiWorkflowCommand(long AgentId) : ICommand<AiWorkflowProjectionResult>;

/// <summary>
/// 投影命令处理：读取当前草稿（无草稿回退已发布快照）→ 解析配置与提示词 → 生成初始图与未映射项。
/// 提示词解析沿用发布口径（冻结正文优先，其次按引用读取），不把草稿里的旧正文当作最新。
/// </summary>
public sealed class ProjectAiWorkflowCommandHandler(
    ISysAiAgentRepository repository,
    ISysAiPromptRepository promptRepository,
    IAiAgentSubAgentStore subAgentStore,
    IAiAgentSkillStore skillStore)
    : ICommandHandler<ProjectAiWorkflowCommand, AiWorkflowProjectionResult>
{
    public async ValueTask<AiWorkflowProjectionResult> Handle(ProjectAiWorkflowCommand command,
        CancellationToken cancellationToken)
    {
        var agent = await repository.GetAsync(command.AgentId, cancellationToken)
                    ?? throw new ServiceException("智能体不存在");
        var version = await repository.GetDraftAsync(agent.Id, cancellationToken)
                      ?? await repository.GetPublishedAsync(agent.Id, cancellationToken)
                      ?? throw new ServiceException("智能体尚未保存草稿，请先填写基础信息并保存草稿");

        var knowledgeIds = await repository.GetKnowledgeIdsAsync(version.Id, cancellationToken);
        var subAgentIds = await subAgentStore.GetSubAgentIdsAsync(version.Id, cancellationToken);
        var skillBindings = await skillStore.GetBindingsAsync(version.Id, cancellationToken);
        var skillVersionIds = skillBindings.Select(static binding => binding.SkillVersionId).ToArray();
        var config = AiAgentConfigCodec.Parse(new SysAiAgentDraftBo
        {
            ConfigJson = version.ConfigJson,
            KnowledgeIds = knowledgeIds
        }, subAgentIds, skillVersionIds);

        if (string.Equals(AiOrchestrationModes.Normalize(config.OrchestrationMode), AiOrchestrationModes.Graph,
                StringComparison.Ordinal) && config.Workflow is not null)
        {
            throw new ServiceException("该智能体已存在编排图，不能重复生成初始图；如需重置请先移除编排图");
        }

        if (string.IsNullOrWhiteSpace(config.ModelKey))
        {
            throw new ServiceException("请先在「运行配置」中选择模型，再进入编排");
        }

        var prompt = AiAgentConfigCodec.GetFrozenPrompt(version.ConfigJson);
        var promptStale = false;
        if (prompt is null)
        {
            var promptKey = config.Prompt?.PromptKey;
            if (string.IsNullOrWhiteSpace(promptKey))
            {
                throw new ServiceException("请先在「运行配置」中选择提示词，再进入编排");
            }

            var entity = await promptRepository.GetByKeyAsync(promptKey, cancellationToken)
                         ?? throw new ServiceException($"提示词'{promptKey}'不存在或已删除，请重新选择提示词");
            prompt = new AiAgentPromptSnapshot(entity.PromptKey, entity.Version ?? 1, entity.Content);
            promptStale = config.Prompt?.Version is { } pinned && pinned != prompt.Version;
        }

        return AiWorkflowProjector.Project(prompt, config, knowledgeIds, subAgentIds, skillVersionIds, promptStale);
    }
}
