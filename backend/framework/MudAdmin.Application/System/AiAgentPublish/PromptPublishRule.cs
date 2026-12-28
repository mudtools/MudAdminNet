using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Application.System;

namespace MudAdmin.Application.System;

/// <summary>提示词解析：发布快照里的冻结提示词优先；草稿按引用读取并校验版本锁定。</summary>
internal sealed class PromptPublishRule(ISysAiPromptRepository promptRepository) : IAiAgentPublishRule
{
    public async Task<AiAgentPublishRuleResult> EvaluateAsync(AiAgentPublishContext context, CancellationToken ct)
    {
        var frozenPrompt = AiAgentConfigCodec.GetFrozenPrompt(context.Version.ConfigJson);
        if (frozenPrompt is not null)
        {
            return new AiAgentPublishRuleResult([], Prompt: frozenPrompt);
        }

        var issues = new List<AiAgentPublishIssue>();
        var promptKey = context.Draft.Prompt?.PromptKey;
        if (string.IsNullOrWhiteSpace(promptKey))
        {
            issues.Add(AiAgentPublishIssues.Blocking("prompt_missing", "智能体未配置提示词"));
            return AiAgentPublishRuleResult.WithIssues(issues);
        }

        var prompt = await promptRepository.GetByKeyAsync(promptKey, ct);
        if (prompt is null)
        {
            issues.Add(AiAgentPublishIssues.Blocking("prompt_missing", $"提示词'{promptKey}'不存在或已删除"));
            return AiAgentPublishRuleResult.WithIssues(issues);
        }

        if (context.Draft.Prompt?.Version is { } expectedVersion && prompt.Version != expectedVersion)
        {
            // 文案必须给出 current/pinned 两个版本号：只说"已更新"用户既不知道差在哪，也不知道该改成什么
            issues.Add(AiAgentPublishIssues.Blocking("prompt_version_conflict",
                $"提示词「{prompt.Name}」已更新到 v{prompt.Version}，当前草稿锁定 v{expectedVersion}；"
                + "请刷新后改选『最新版本』，或先确认改版内容再发布"));
            return AiAgentPublishRuleResult.WithIssues(issues);
        }

        return new AiAgentPublishRuleResult([],
            Prompt: new AiAgentPromptSnapshot(prompt.PromptKey, prompt.Version ?? 1, prompt.Content));
    }
}
