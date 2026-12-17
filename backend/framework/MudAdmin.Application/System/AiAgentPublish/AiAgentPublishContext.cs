using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Domain.System;
using MudAdmin.Application.System.Ports;

namespace MudAdmin.Application.System.AiAgentPublish;

/// <summary>发布校验只读上下文：一次校验一份，只作为方法参数传递，不跨请求复用。</summary>
internal sealed record AiAgentPublishContext(
    SysAiAgent Agent,
    SysAiAgentVersion Version,
    AiAgentDraftConfig Draft,
    IReadOnlyList<long> SubAgentIds,
    IReadOnlyList<AiAgentSkillBinding> SkillBindings,
    IReadOnlyList<long> KnowledgeIds,
    bool HasSubAgentStore,
    bool HasSkillStore);

/// <summary>单条发布规则结果：问题列表 + 仅提示词/模型规则产出的快照。</summary>
internal sealed record AiAgentPublishRuleResult(
    IReadOnlyList<AiAgentPublishIssue> Issues,
    AiAgentPromptSnapshot? Prompt = null,
    AiModelCatalogItem? Model = null)
{
    internal static readonly AiAgentPublishRuleResult Empty = new([]);

    internal static AiAgentPublishRuleResult WithIssues(IReadOnlyList<AiAgentPublishIssue> issues) => new(issues);
}
