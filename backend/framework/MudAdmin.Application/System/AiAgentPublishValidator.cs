using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System;

/// <summary>
/// 发布校验的唯一事实源：发布命令与发布体检端点共用，避免两套规则漂移。
/// 只读取依赖并返回诊断，不写库、不改状态。
/// </summary>
public sealed class AiAgentPublishValidator(
    ISysAiAgentRepository repository,
    ISysAiPromptRepository promptRepository,
    IAiModelCatalog modelCatalog,
    IAiAgentMcpStore mcpStore,
    IAiKnowledgeCatalog? knowledgeCatalog = null,
    IAiKnowledgeBindingAuthorizer? knowledgeBindingAuthorizer = null,
    IAiMcpServerDirectory? mcpServerDirectory = null,
    IAiAgentSubAgentStore? subAgentStore = null,
    ISysAiSkillRepository? skillRepository = null,
    ISysAiSkillVersionRepository? skillVersionRepository = null,
    IAiAgentSkillStore? skillStore = null,
    IAiToolGrantProvider? toolGrantProvider = null)
{
    public async Task<AiAgentPublishValidation> ValidateAsync(SysAiAgent agent, SysAiAgentVersion version,
        CancellationToken ct = default)
    {
        var issues = new List<AiAgentPublishIssue>();
        // 子智能体引用只存关系表（快照 JSON 已剥离），发布体检必须回读，不能依赖 ConfigJson；
        // 回填值同时喂给配置解析，避免 hierarchical 快照因 JSON 无 ID 被 codec 误判为漏配。
        var subAgentIds = subAgentStore is null
            ? []
            : await subAgentStore.GetSubAgentIdsAsync(version.Id, ct);
        // 技能引用同为关系表唯一真相（快照 JSON 已剥离）：回读后喂给配置解析，
        // 并把冻结版本带到校验器做“内容是否已被替换”的诊断。
        var skillBindings = skillStore is null
            ? []
            : await skillStore.GetBindingsAsync(version.Id, ct);
        var draft = AiAgentConfigCodec.Parse(new SysAiAgentDraftBo
        {
            ConfigJson = version.ConfigJson,
            KnowledgeIds = await repository.GetKnowledgeIdsAsync(version.Id, ct)
        }, subAgentIds, skillBindings.Select(binding => binding.SkillVersionId).ToArray());

        var promptSnapshot = await ResolvePromptAsync(draft, version, issues, ct);
        var model = await ResolveModelAsync(draft, issues, ct);
        await ValidateKnowledgeAsync(draft.Knowledge, draft.Knowledge?.Ids ?? [], issues, ct);
        await ValidateMcpAsync(version.Id, issues, ct);
        await ValidateSubAgentsAsync(agent, draft.Mode, subAgentIds, issues, ct);
        await ValidateSkillsAsync(skillBindings, issues, ct);

        return new AiAgentPublishValidation(draft, promptSnapshot, model, new AiAgentPublishCheckResult(issues));
    }

    private async Task<AiAgentPromptSnapshot?> ResolvePromptAsync(AiAgentDraftConfig draft, SysAiAgentVersion version,
        List<AiAgentPublishIssue> issues, CancellationToken ct)
    {
        var frozenPrompt = AiAgentConfigCodec.GetFrozenPrompt(version.ConfigJson);
        if (frozenPrompt is not null)
        {
            return frozenPrompt;
        }
        var promptKey = draft.Prompt?.PromptKey;
        if (string.IsNullOrWhiteSpace(promptKey))
        {
            issues.Add(Blocking("prompt_missing", "智能体未配置提示词"));
            return null;
        }
        var prompt = await promptRepository.GetByKeyAsync(promptKey, ct);
        if (prompt is null)
        {
            issues.Add(Blocking("prompt_missing", $"提示词'{promptKey}'不存在或已删除"));
            return null;
        }
        if (draft.Prompt?.Version is { } expectedVersion && prompt.Version != expectedVersion)
        {
            // 文案必须给出 current/pinned 两个版本号：只说"已更新"用户既不知道差在哪，也不知道该改成什么
            issues.Add(Blocking("prompt_version_conflict",
                $"提示词「{prompt.Name}」已更新到 v{prompt.Version}，当前草稿锁定 v{expectedVersion}；"
                + "请刷新后改选『最新版本』，或先确认改版内容再发布"));
            return null;
        }
        return new AiAgentPromptSnapshot(prompt.PromptKey, prompt.Version ?? 1, prompt.Content);
    }

    private async Task<AiModelCatalogItem?> ResolveModelAsync(AiAgentDraftConfig draft,
        List<AiAgentPublishIssue> issues, CancellationToken ct)
    {
        var model = await modelCatalog.FindAsync(draft.ModelKey, ct);
        if (model is null || !model.Enabled)
        {
            issues.Add(Blocking("model_unavailable", $"模型'{draft.ModelKey}'不存在或未启用"));
            return null;
        }
        if (!string.Equals(model.ModelType, AiModelTypes.Chat, StringComparison.OrdinalIgnoreCase))
        {
            issues.Add(Blocking("model_type_invalid", "智能体只能使用 Chat 类型模型"));
            return null;
        }
        return model;
    }

    private async Task ValidateKnowledgeAsync(AiAgentKnowledgeConfig? knowledge, IReadOnlyList<long> knowledgeIds,
        List<AiAgentPublishIssue> issues, CancellationToken ct)
    {
        if (knowledgeIds.Count == 0)
        {
            return;
        }
        if (knowledgeBindingAuthorizer is null || knowledgeCatalog is null)
        {
            issues.Add(Blocking("knowledge_module_missing", "知识库模块未启用，无法发布绑定了知识库的智能体"));
            return;
        }

        // 重排只影响排序质量而非正确性，缺失不阻断发布；多库召回更容易出现跨库分数不可比。
        if (knowledge is { RecallEnabled: true } && knowledgeIds.Count >= 2
            && string.IsNullOrWhiteSpace(knowledge.RerankModelKey))
        {
            issues.Add(Warning("knowledge_rerank_suggested",
                "绑定了多个知识库但未配置重排模型，多库召回的排序质量可能不稳定；建议配置 Rerank 模型"));
        }

        try
        {
            await knowledgeBindingAuthorizer.EnsureCanBindAsync(knowledgeIds, ct);
        }
        catch (ServiceException ex)
        {
            issues.Add(Blocking("knowledge_forbidden", ex.Message));
        }

        var health = await knowledgeCatalog.GetHealthAsync(knowledgeIds, ct);
        foreach (var item in health)
        {
            if (!item.Exists || !item.Enabled)
            {
                issues.Add(Blocking("knowledge_unavailable",
                    $"知识库不存在或已停用：#{item.KnowledgeId} {item.Name}"));
                continue;
            }
            if (!item.EmbeddingModelEnabled)
            {
                issues.Add(Blocking("knowledge_embedding_disabled",
                    $"知识库「{item.Name}」的 Embedding 模型已停用，运行期将无法召回"));
            }
            else if (item.EmbeddingDimension <= 0)
            {
                issues.Add(Blocking("knowledge_embedding_dimension",
                    $"知识库「{item.Name}」的 Embedding 模型未声明维度，运行期无法向量检索"));
            }
            if (item.ReadyDocumentCount == 0)
            {
                issues.Add(Warning("knowledge_documents_empty",
                    $"知识库「{item.Name}」当前无可召回文档"));
            }
            if (item.FailedDocumentCount > 0)
            {
                issues.Add(Warning("knowledge_documents_failed",
                    $"知识库「{item.Name}」有 {item.FailedDocumentCount} 个文档索引失败"));
            }
            if (item.SyncingDocumentCount > 0)
            {
                issues.Add(Warning("knowledge_documents_syncing",
                    $"知识库「{item.Name}」有 {item.SyncingDocumentCount} 个文档正在索引，发布后可能暂时召回不全"));
            }
        }
    }

    private async Task ValidateMcpAsync(long agentVersionId, List<AiAgentPublishIssue> issues, CancellationToken ct)
    {
        var serverIds = await mcpStore.GetServerIdsAsync(agentVersionId, ct);
        if (serverIds.Count == 0)
        {
            return;
        }
        if (mcpServerDirectory is null)
        {
            issues.Add(Blocking("mcp_module_missing", "MCP 服务模块未启用，无法发布绑定了 MCP 服务的智能体"));
            return;
        }
        var enabled = (await mcpServerDirectory.ListEnabledAsync(ct)).Select(server => server.Id).ToHashSet();
        var unavailable = serverIds.Where(id => !enabled.Contains(id)).ToArray();
        if (unavailable.Length > 0)
        {
            issues.Add(Blocking("mcp_unavailable", $"MCP 服务不存在或已停用：{string.Join("、", unavailable)}"));
        }
    }

    /// <summary>
    /// 子智能体引用校验：禁止自绑定；禁止未发布 / 已停用 / 可见端不含当前端的子智能体；
    /// 沿「当前草稿边 + 已发布快照边」做 DFS 环检测，成环直接阻断发布。
    /// </summary>
    private Task ValidateSubAgentsAsync(SysAiAgent agent, string mode, IReadOnlyList<long> subAgentIds,
        List<AiAgentPublishIssue> issues, CancellationToken ct)
    {
        var hierarchical = string.Equals(mode, AiAgentModes.Hierarchical, StringComparison.Ordinal);
        if (!hierarchical && subAgentIds.Count == 0)
        {
            return Task.CompletedTask;
        }
        if (subAgentStore is null)
        {
            issues.Add(Blocking("subagent_store_missing", "子智能体关系存储未装配，无法发布 hierarchical 智能体"));
            return Task.CompletedTask;
        }
        return ValidateSubAgentsCoreAsync(agent, mode, subAgentIds, issues, ct);
    }

    private async Task ValidateSubAgentsCoreAsync(SysAiAgent agent, string mode, IReadOnlyList<long> subAgentIds,
        List<AiAgentPublishIssue> issues, CancellationToken ct)
    {
        if (string.Equals(mode, AiAgentModes.Hierarchical, StringComparison.Ordinal) && subAgentIds.Count == 0)
        {
            issues.Add(Blocking(AiChatErrorCodes.SubAgentUnavailable, "hierarchical 模式必须至少引用一个子智能体"));
            return;
        }

        var parentDomains = string.IsNullOrWhiteSpace(agent.VisibleDomains)
            ? [SysAiAgent.AdminDomain]
            : agent.VisibleDomains.Split(SysAiAgent.VisibleDomainsSeparator, StringSplitOptions.TrimEntries);
        foreach (var subAgentId in subAgentIds)
        {
            if (subAgentId == agent.Id)
            {
                issues.Add(Blocking(AiChatErrorCodes.AgentCycleDetected, "不能绑定自身为子智能体"));
                continue;
            }

            var subAgent = await repository.GetAsync(subAgentId, ct);
            if (subAgent is null || !subAgent.IsEnabled)
            {
                issues.Add(Blocking(AiChatErrorCodes.SubAgentUnavailable, $"子智能体不存在或已停用：#{subAgentId}"));
                continue;
            }
            if (await repository.GetPublishedAsync(subAgentId, ct) is null)
            {
                issues.Add(Blocking(AiChatErrorCodes.SubAgentUnavailable, $"子智能体尚未发布，无法被引用：#{subAgentId}"));
                continue;
            }

            // 子智能体适用端必须覆盖父智能体的全部端，否则父在对应端子调用会直接不可用
            var invisible = parentDomains.Where(domain => !subAgent.AllowsDomain(domain)).ToArray();
            if (invisible.Length > 0)
            {
                issues.Add(Blocking(AiChatErrorCodes.SubAgentUnavailable,
                    $"子智能体「{subAgent.Name}」的适用端不含父智能体的 {string.Join("、", invisible)}，该端将无法调用"));
            }
        }

        var cycle = await FindReferenceCycleAsync(agent.Id, subAgentIds, ct);
        if (cycle is not null)
        {
            issues.Add(Blocking(AiChatErrorCodes.AgentCycleDetected,
                $"子智能体引用存在循环：{string.Join(" → ", cycle.Select(id => $"#{id}"))}"));
        }
    }

    /// <summary>
    /// 技能引用校验：绑定版本或所属技能不存在 / 已删除 / 已停用直接阻断；
    /// 绑定版本落后最新版本时给出非阻断 Warning（可在智能体编排中升级）。
    /// </summary>
    private async Task ValidateSkillsAsync(IReadOnlyList<AiAgentSkillBinding> bindings,
        List<AiAgentPublishIssue> issues, CancellationToken ct)
    {
        if (bindings.Count == 0)
        {
            return;
        }
        if (skillStore is null)
        {
            issues.Add(Blocking("skill_store_missing", "技能关系存储未装配，无法发布绑定了技能的智能体"));
            return;
        }
        if (skillRepository is null || skillVersionRepository is null)
        {
            issues.Add(Blocking("skill_module_missing", "技能模块未启用，无法发布绑定了技能的智能体"));
            return;
        }

        // 全量已授权 ToolKey 集合：复用工具授权端口（ListAsync），避免新增独立查询路径；未装配则跳过该 Warning。
        var grantedToolKeys = toolGrantProvider is null
            ? null
            : (await toolGrantProvider.ListAsync(ct))
                .Select(entry => entry.ToolKey)
                .ToHashSet(StringComparer.Ordinal);

        foreach (var binding in bindings)
        {
            var version = await skillVersionRepository.GetAsync(binding.SkillVersionId, ct);
            if (version is null)
            {
                issues.Add(Blocking(AiChatErrorCodes.SkillUnavailable,
                    $"技能版本不存在或已删除：#{binding.SkillVersionId}"));
                continue;
            }
            var skill = await skillRepository.GetAsync(version.SkillId, ct);
            if (skill is null)
            {
                issues.Add(Blocking(AiChatErrorCodes.SkillUnavailable,
                    $"技能不存在或已删除：#{version.SkillId}"));
                continue;
            }
            if (!skill.IsEnabled)
            {
                issues.Add(Blocking(AiChatErrorCodes.SkillUnavailable,
                    $"技能已停用：#{skill.Id} {skill.Name}"));
                continue;
            }
            var latest = await skillVersionRepository.GetLatestAsync(skill.Id, ct);
            if (latest is not null && version.VersionNo < latest.VersionNo)
            {
                issues.Add(Warning("skill_version_outdated",
                    $"技能「{skill.Name}」绑定 v{version.VersionNo}，当前最新 v{latest.VersionNo}，可在编排中升级"));
            }
            // 绑定技能若未授权给任何角色，非超管运行期将看不到该技能工具（超管旁路），给出不阻断的 Warning
            if (grantedToolKeys is not null && !grantedToolKeys.Contains(AiToolKeys.Skill(skill.Name)))
            {
                issues.Add(Warning("skill_not_granted",
                    $"技能「{skill.Name}」未授权给任何角色，普通用户运行期将看不到该技能工具（超级管理员不受影响）"));
            }
        }
    }

    /// <summary>
    /// 父→子图环检测：根边取当前草稿的子智能体声明，其余边取各智能体<b>已发布快照</b>的引用；
    /// 命中环时返回一条可读链路（含回到起点的最后一段）。
    /// </summary>
    private async Task<List<long>?> FindReferenceCycleAsync(long rootAgentId, IReadOnlyList<long> draftEdges,
        CancellationToken ct)
    {
        var publishedRefs = new Dictionary<long, IReadOnlyList<long>>();

        async Task<IReadOnlyList<long>> RefsOfAsync(long agentId)
        {
            if (publishedRefs.TryGetValue(agentId, out var cached))
            {
                return cached;
            }
            var version = await repository.GetPublishedAsync(agentId, ct);
            var refs = version is null ? [] : await subAgentStore!.GetSubAgentIdsAsync(version.Id, ct);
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

    private static AiAgentPublishIssue Blocking(string code, string message)
        => new(code, AiAgentPublishIssueLevels.Blocking, message);

    private static AiAgentPublishIssue Warning(string code, string message)
        => new(code, AiAgentPublishIssueLevels.Warning, message);
}

public sealed record AiAgentPublishValidation(AiAgentDraftConfig Draft, AiAgentPromptSnapshot? Prompt,
    AiModelCatalogItem? Model, AiAgentPublishCheckResult Check);
