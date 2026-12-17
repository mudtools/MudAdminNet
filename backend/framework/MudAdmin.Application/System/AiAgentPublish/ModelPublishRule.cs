using MudAdmin.Api.Contracts.Ai;

namespace MudAdmin.Application.System.AiAgentPublish;

/// <summary>模型解析：必须存在、已启用且为 Chat 类型。</summary>
internal sealed class ModelPublishRule(IAiModelCatalog modelCatalog) : IAiAgentPublishRule
{
    public async Task<AiAgentPublishRuleResult> EvaluateAsync(AiAgentPublishContext context, CancellationToken ct)
    {
        var issues = new List<AiAgentPublishIssue>();
        var model = await modelCatalog.FindAsync(context.Draft.ModelKey, ct);
        if (model is null || !model.Enabled)
        {
            issues.Add(AiAgentPublishIssues.Blocking("model_unavailable",
                $"模型'{context.Draft.ModelKey}'不存在或未启用"));
            return AiAgentPublishRuleResult.WithIssues(issues);
        }
        if (!string.Equals(model.ModelType, AiModelTypes.Chat, StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(AiAgentPublishIssues.Blocking("model_type_invalid", "智能体只能使用 Chat 类型模型"));
            return AiAgentPublishRuleResult.WithIssues(issues);
        }
        return new AiAgentPublishRuleResult([], Model: model);
    }
}
