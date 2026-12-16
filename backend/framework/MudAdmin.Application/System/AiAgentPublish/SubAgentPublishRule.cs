using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.AiAgentPublish;

/// <summary>
/// 子智能体引用校验：禁止自绑定；禁止未发布 / 已停用 / 可见端不含当前端的子智能体；
/// 沿「当前草稿边 + 已发布快照边」做 DFS 环检测，成环直接阻断发布。
/// </summary>
internal sealed class SubAgentPublishRule(
    ISysAiAgentRepository repository,
    IEnumerable<IAiAgentSubAgentStore> subAgentStores) : IAiAgentPublishRule
{
    private readonly IAiAgentSubAgentStore? _subAgentStore =
        AiAgentPublishOptionalPorts.SingleOrNone(subAgentStores, "子智能体关系存储");

    public async Task<AiAgentPublishRuleResult> EvaluateAsync(AiAgentPublishContext context, CancellationToken ct)
    {
        var issues = new List<AiAgentPublishIssue>();
        var hierarchical = string.Equals(context.Draft.Mode, AiAgentModes.Hierarchical, StringComparison.Ordinal);
        if (!hierarchical && context.SubAgentIds.Count == 0)
        {
            return AiAgentPublishRuleResult.Empty;
        }

        var subAgentStore = _subAgentStore;
        if (!context.HasSubAgentStore || subAgentStore is null)
        {
            issues.Add(AiAgentPublishIssues.Blocking("subagent_store_missing",
                "子智能体关系存储未装配，无法发布 hierarchical 智能体"));
            return AiAgentPublishRuleResult.WithIssues(issues);
        }

        if (hierarchical && context.SubAgentIds.Count == 0)
        {
            issues.Add(AiAgentPublishIssues.Blocking(AiChatErrorCodes.SubAgentUnavailable,
                "hierarchical 模式必须至少引用一个子智能体"));
            return AiAgentPublishRuleResult.WithIssues(issues);
        }

        var agent = context.Agent;
        var parentDomains = string.IsNullOrWhiteSpace(agent.VisibleDomains)
            ? [SysAiAgent.AdminDomain]
            : agent.VisibleDomains.Split(SysAiAgent.VisibleDomainsSeparator, StringSplitOptions.TrimEntries);
        foreach (var subAgentId in context.SubAgentIds)
        {
            if (subAgentId == agent.Id)
            {
                issues.Add(AiAgentPublishIssues.Blocking(AiChatErrorCodes.AgentCycleDetected, "不能绑定自身为子智能体"));
                continue;
            }

            var subAgent = await repository.GetAsync(subAgentId, ct);
            if (subAgent is null || !subAgent.IsEnabled)
            {
                issues.Add(AiAgentPublishIssues.Blocking(AiChatErrorCodes.SubAgentUnavailable,
                    $"子智能体不存在或已停用：#{subAgentId}"));
                continue;
            }
            if (await repository.GetPublishedAsync(subAgentId, ct) is null)
            {
                issues.Add(AiAgentPublishIssues.Blocking(AiChatErrorCodes.SubAgentUnavailable,
                    $"子智能体尚未发布，无法被引用：#{subAgentId}"));
                continue;
            }

            // 子智能体适用端必须覆盖父智能体的全部端，否则父在对应端子调用会直接不可用
            var invisible = parentDomains.Where(domain => !subAgent.AllowsDomain(domain)).ToArray();
            if (invisible.Length > 0)
            {
                issues.Add(AiAgentPublishIssues.Blocking(AiChatErrorCodes.SubAgentUnavailable,
                    $"子智能体「{subAgent.Name}」的适用端不含父智能体的 {string.Join("、", invisible)}，该端将无法调用"));
            }
        }

        var cycle = await FindReferenceCycleAsync(agent.Id, context.SubAgentIds, subAgentStore, ct);
        if (cycle is not null)
        {
            issues.Add(AiAgentPublishIssues.Blocking(AiChatErrorCodes.AgentCycleDetected,
                $"子智能体引用存在循环：{string.Join(" → ", cycle.Select(id => $"#{id}"))}"));
        }
        return AiAgentPublishRuleResult.WithIssues(issues);
    }

    /// <summary>
    /// 父→子图环检测：根边取当前草稿的子智能体声明，其余边取各智能体已发布快照的引用；
    /// 命中环时返回一条可读链路（含回到起点的最后一段）。
    /// </summary>
    private async Task<List<long>?> FindReferenceCycleAsync(long rootAgentId, IReadOnlyList<long> draftEdges,
        IAiAgentSubAgentStore subAgentStore, CancellationToken ct)
    {
        var publishedRefs = new Dictionary<long, IReadOnlyList<long>>();

        async Task<IReadOnlyList<long>> RefsOfAsync(long agentId)
        {
            if (publishedRefs.TryGetValue(agentId, out var cached))
            {
                return cached;
            }
            var version = await repository.GetPublishedAsync(agentId, ct);
            var refs = version is null ? [] : await subAgentStore.GetSubAgentIdsAsync(version.Id, ct);
            publishedRefs[agentId] = refs;
            return refs;
        }

        var visiting = new HashSet<long> { rootAgentId };

        async Task<List<long>?> VisitAsync(long current, List<long> path)
        {
            var edges = path.Count == 0 ? draftEdges : await RefsOfAsync(current);
            foreach (var next in edges)
            {
                if (next <= 0)
                {
                    continue;
                }
                if (visiting.Contains(next))
                {
                    return [.. path, current, next];
                }

                visiting.Add(next);
                var found = await VisitAsync(next, [.. path, current]);
                if (found is not null)
                {
                    return found;
                }
                visiting.Remove(next);
            }
            return null;
        }

        return await VisitAsync(rootAgentId, []);
    }
}
