using System.Globalization;
using MudAdmin.Application.System;

using FreeSql;
using MudAdmin.Application.System;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Application.System;
using MudAdmin.Domain.AI;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.Application.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>AI 资产读侧投影与引用回填（提示词 / 智能体共用）。</summary>
internal static class SysAiAssetMapper
{
    public static SysAiPromptVo ToPromptVo(SysAiPrompt entity) => new()
    {
        Id = entity.Id,
        PromptKey = entity.PromptKey,
        Name = entity.Name,
        Content = entity.Content,
        Remark = entity.Remark,
        Version = entity.Version,
        CreateTime = entity.CreateTime,
        UpdateTime = entity.UpdateTime,
        IsSlot = AiPromptSlots.IsSlot(entity.PromptKey),
        IsSystemPrompt = AiSystemPrompts.IsSystemPrompt(entity.PromptKey)
    };

    /// <summary>回填引用计数（无引用时三项保持 0，前端显示「未引用」）。</summary>
    public static void ApplyReferences(SysAiPromptVo vo, AiPromptReferenceSummary? summary)
    {
        var value = summary ?? AiPromptReferenceSummary.None;
        vo.ReferenceDraft = value.Draft;
        vo.ReferenceDraftStale = value.DraftPinnedStale;
        vo.ReferencePublished = value.Published;
    }

    public static SysAiPromptReferenceVo ToPromptReferenceVo(AiPromptReferenceItem item) => new()
    {
        AgentId = item.AgentId,
        AgentKey = item.AgentKey,
        AgentName = item.AgentName,
        Scope = item.Scope,
        PinnedVersion = item.PinnedVersion
    };

    public static SysAiAgentVo ToAgentVo(SysAiAgent entity, IReadOnlyList<SysAiAgentVersion> versions)
    {
        var draft = versions.Where(v => v.Status == SysAiAgentVersion.Draft)
            .OrderByDescending(v => v.VersionNo).FirstOrDefault();
        var published = versions.Where(v => v.Status == SysAiAgentVersion.Published)
            .OrderByDescending(v => v.VersionNo).FirstOrDefault();
        var configJson = draft?.ConfigJson ?? published?.ConfigJson;
        _ = AiAgentConfigCodec.TryGetOrchestrationSummary(configJson, out var orchestrationMode,
            out var workflowNodeCount);
        return new SysAiAgentVo
        {
            Id = entity.Id,
            AgentKey = entity.AgentKey,
            Name = entity.Name,
            Description = entity.Description,
            Icon = entity.Icon,
            Status = entity.Status,
            VisibleDomains = entity.VisibleDomains,
            IsBuiltIn = entity.IsBuiltIn,
            OrchestrationMode = orchestrationMode,
            WorkflowNodeCount = workflowNodeCount,
            DraftVersionId = draft?.Id,
            PublishedVersionId = published?.Id,
            PublishedVersionNo = published?.VersionNo,
            Version = entity.Version,
            CreateTime = entity.CreateTime,
            UpdateTime = entity.UpdateTime
        };
    }

    public static async Task<IReadOnlyList<SysAiAgentVersionVo>> ToVersionVosAsync(IAiAgentKnowledgeStore knowledgeStore,
        IAiAgentMcpStore mcpStore, IAiAgentSubAgentStore subAgentStore, IAiAgentSkillStore skillStore,
        IReadOnlyList<SysAiAgentVersion> rows, CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }
        var versionIds = rows.Select(row => row.Id).ToArray();
        var refs = await knowledgeStore.GetIdsByVersionsAsync(versionIds, cancellationToken);
        var mcpRefs = await mcpStore.GetServerIdsByVersionsAsync(versionIds, cancellationToken);
        var subAgentRefs = await subAgentStore.GetSubAgentIdsByVersionsAsync(versionIds, cancellationToken);
        var skillRefs = await skillStore.GetBindingsByVersionsAsync(versionIds, cancellationToken);
        return rows.Select(row => new SysAiAgentVersionVo
        {
            Id = row.Id,
            AgentId = row.AgentId,
            VersionNo = row.VersionNo,
            Status = row.Status,
            ConfigJson = row.ConfigJson,
            ConfigHash = row.ConfigHash,
            PublishedAt = row.PublishedAt,
            KnowledgeIds = refs.TryGetValue(row.Id, out var knowledgeIds) ? knowledgeIds : [],
            McpServerIds = mcpRefs.TryGetValue(row.Id, out var mcpServerIds)
                ? mcpServerIds.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray() : [],
            SubAgentIds = subAgentRefs.TryGetValue(row.Id, out var subAgentIds) ? subAgentIds : [],
            SkillVersionIds = skillRefs.TryGetValue(row.Id, out var skillBindings)
                ? skillBindings.Select(binding => binding.SkillVersionId).ToArray() : [],
            Version = row.Version,
            CreateTime = row.CreateTime,
            UpdateTime = row.UpdateTime
        }).ToList();
    }

    internal static async Task<IReadOnlyList<SysAiAgentVersion>> LoadCurrentVersionsAsync(IFreeSql fsql,
        long[] agentIds, CancellationToken cancellationToken)
    {
        if (agentIds.Length == 0)
        {
            return [];
        }
        return await fsql.Select<SysAiAgentVersion>()
            .Where(a => agentIds.Contains(a.AgentId)
                        && (a.Status == SysAiAgentVersion.Draft || a.Status == SysAiAgentVersion.Published))
            .ToListAsync(cancellationToken);
    }
}
