namespace MudAdmin.Application.System.AiAgentPublish;

/// <summary>发布校验规则：只读上下文并返回自己负责的问题；规则之间不互相调用。</summary>
internal interface IAiAgentPublishRule
{
    Task<AiAgentPublishRuleResult> EvaluateAsync(AiAgentPublishContext context, CancellationToken ct);
}
