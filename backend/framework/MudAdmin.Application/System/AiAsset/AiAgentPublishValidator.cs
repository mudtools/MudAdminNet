using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System;
using MudAdmin.Domain.AI;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.Application.System;

namespace MudAdmin.Application.System;

/// <summary>
/// 发布校验的唯一事实源：发布命令与发布体检端点共用，避免两套规则漂移。
/// 本类只做编排与结果聚合，各规则只读依赖并返回诊断。
/// </summary>
public sealed class AiAgentPublishValidator
{
    private readonly AiAgentPublishContextLoader _contextLoader;
    private readonly IAiAgentPublishRule[] _rules;

    internal AiAgentPublishValidator(AiAgentPublishContextLoader contextLoader,
        IEnumerable<IAiAgentPublishRule> rules)
    {
        _contextLoader = contextLoader;
        _rules = rules.ToArray();
        if (_rules.Length == 0)
        {
            throw new InvalidOperationException("AI 发布校验规则未注册");
        }
    }

    public async Task<AiAgentPublishValidation> ValidateAsync(SysAiAgent agent, SysAiAgentVersion version,
        CancellationToken ct = default)
    {
        var context = await _contextLoader.LoadAsync(agent, version, ct);
        var issues = new List<AiAgentPublishIssue>();
        AiAgentPromptSnapshot? prompt = null;
        AiModelCatalogItem? model = null;
        foreach (var rule in _rules)
        {
            var result = await rule.EvaluateAsync(context, ct);
            issues.AddRange(result.Issues);
            prompt ??= result.Prompt;
            model ??= result.Model;
        }

        return new AiAgentPublishValidation(context.Draft, prompt, model, new AiAgentPublishCheckResult(issues));
    }
}

public sealed record AiAgentPublishValidation(AiAgentDraftConfig Draft, AiAgentPromptSnapshot? Prompt,
    AiModelCatalogItem? Model, AiAgentPublishCheckResult Check);
