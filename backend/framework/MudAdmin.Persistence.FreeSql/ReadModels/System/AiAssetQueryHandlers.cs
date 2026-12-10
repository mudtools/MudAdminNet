using System.Globalization;

using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>提示词分页与详情读模型；引用计数按页批量汇总（一次解析，无 N+1）。</summary>
public sealed class GetSysAiPromptPageQueryHandler(IFreeSql fsql, IAiPromptReferenceReader referenceReader)
    : IQueryHandler<GetSysAiPromptPageQuery, PageResult<SysAiPromptVo>>
{
    public async ValueTask<PageResult<SysAiPromptVo>> Handle(GetSysAiPromptPageQuery query,
        CancellationToken cancellationToken)
    {
        var filter = query.Query;
        // 槽位键来自注册表常量，按 IN / NOT IN 过滤，避免给表加派生列
        var slotKeys = AiPromptSlots.All.Select(slot => slot.Key).ToList();
        var select = fsql.Select<SysAiPrompt>()
            .WhereIf(!string.IsNullOrWhiteSpace(filter.PromptKey), a => a.PromptKey.Contains(filter.PromptKey!))
            .WhereIf(!string.IsNullOrWhiteSpace(filter.Name), a => a.Name.Contains(filter.Name!))
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.PromptKey.Contains(query.Keyword!) || a.Name.Contains(query.Keyword!))
            .WhereIf(filter.IsSlot == true, a => slotKeys.Contains(a.PromptKey))
            .WhereIf(filter.IsSlot == false, a => !slotKeys.Contains(a.PromptKey));
        var page = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);
        var rows = await select.OrderByDescending(a => a.UpdateTime).OrderBy(a => a.Id)
            .Page(page.PageNum, page.PageSize).ToListAsync(cancellationToken);

        var vos = rows.Select(SysAiAssetMapper.ToPromptVo).ToList();
        var summaries = await referenceReader.GetSummariesAsync(
            vos.Select(vo => vo.PromptKey).ToArray(), cancellationToken);
        foreach (var vo in vos)
        {
            SysAiAssetMapper.ApplyReferences(vo, summaries.GetValueOrDefault(vo.PromptKey));
        }

        return PageResult.Build(vos, total);
    }
}

public sealed class GetSysAiPromptQueryHandler(IFreeSql fsql, IAiPromptReferenceReader referenceReader)
    : IQueryHandler<GetSysAiPromptQuery, SysAiPromptVo?>
{
    public async ValueTask<SysAiPromptVo?> Handle(GetSysAiPromptQuery query, CancellationToken cancellationToken)
    {
        var entity = await fsql.Select<SysAiPrompt>().Where(a => a.Id == query.Id).FirstAsync(cancellationToken);
        if (entity is null)
        {
            return null;
        }

        var vo = SysAiAssetMapper.ToPromptVo(entity);
        var summary = (await referenceReader.GetSummariesAsync([entity.PromptKey], cancellationToken))
            .GetValueOrDefault(entity.PromptKey);
        SysAiAssetMapper.ApplyReferences(vo, summary);
        vo.References = (await referenceReader.GetReferencesAsync(entity.PromptKey, cancellationToken))
            .Select(SysAiAssetMapper.ToPromptReferenceVo)
            .ToArray();
        return vo;
    }
}

/// <summary>
/// 提示词版本历史读模型：列表只给元数据，正文只回填最新一版（详情页按需切换版本）。
/// 避免一次把 N 个 100k 正文塞进响应体。
/// </summary>
public sealed class GetSysAiPromptVersionsQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysAiPromptVersionsQuery, IReadOnlyList<SysAiPromptVersionVo>>
{
    public async ValueTask<IReadOnlyList<SysAiPromptVersionVo>> Handle(GetSysAiPromptVersionsQuery query,
        CancellationToken cancellationToken)
    {
        var rows = await fsql.Select<SysAiPromptVersion>().Where(a => a.PromptId == query.PromptId)
            .OrderByDescending(a => a.Version).ToListAsync(cancellationToken);
        return rows.Select((row, index) => new SysAiPromptVersionVo
        {
            Version = row.Version,
            Name = row.Name,
            Remark = row.Remark,
            ContentLength = row.Content.Length,
            CreateBy = row.CreateBy,
            CreateTime = row.CreateTime,
            // 只回填最新版正文：进入抽屉时就能直接读，切换旧版再按需取
            Content = index == 0 || query.IncludeVersion == row.Version ? row.Content : null
        }).ToArray();
    }
}

/// <summary>智能体分页与详情读模型；当前草稿/已发布版本批量回填，避免逐行查询。</summary>
public sealed class GetSysAiAgentPageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysAiAgentPageQuery, PageResult<SysAiAgentVo>>
{
    public async ValueTask<PageResult<SysAiAgentVo>> Handle(GetSysAiAgentPageQuery query,
        CancellationToken cancellationToken)
    {
        var filter = query.Query;
        var select = fsql.Select<SysAiAgent>()
            .WhereIf(!string.IsNullOrWhiteSpace(filter.AgentKey), a => a.AgentKey.Contains(filter.AgentKey!))
            .WhereIf(!string.IsNullOrWhiteSpace(filter.Name), a => a.Name.Contains(filter.Name!))
            .WhereIf(!string.IsNullOrWhiteSpace(filter.Status), a => a.Status == filter.Status)
            .WhereIf(filter.IsBuiltIn.HasValue, a => a.IsBuiltIn == filter.IsBuiltIn)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.AgentKey.Contains(query.Keyword!) || a.Name.Contains(query.Keyword!)
                || a.Description!.Contains(query.Keyword!));
        var page = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);
        var rows = await select.OrderByDescending(a => a.UpdateTime).OrderBy(a => a.Id)
            .Page(page.PageNum, page.PageSize).ToListAsync(cancellationToken);
        var versions = await SysAiAssetMapper.LoadCurrentVersionsAsync(fsql, rows.Select(a => a.Id).ToArray(), cancellationToken);
        return PageResult.Build(rows.Select(a => SysAiAssetMapper.ToAgentVo(a, versions)).ToList(), total);
    }
}

public sealed class GetSysAiAgentQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysAiAgentQuery, SysAiAgentVo?>
{
    public async ValueTask<SysAiAgentVo?> Handle(GetSysAiAgentQuery query, CancellationToken cancellationToken)
    {
        var entity = await fsql.Select<SysAiAgent>().Where(a => a.Id == query.Id).FirstAsync(cancellationToken);
        if (entity is null)
        {
            return null;
        }
        var versions = await SysAiAssetMapper.LoadCurrentVersionsAsync(fsql, [entity.Id], cancellationToken);
        return SysAiAssetMapper.ToAgentVo(entity, versions);
    }
}

/// <summary>版本列表/详情读模型；知识、MCP、子智能体与技能包引用只从归一关系表批量回填。</summary>
public sealed class GetSysAiAgentVersionsQueryHandler(IFreeSql fsql, IAiAgentKnowledgeStore knowledgeStore,
    IAiAgentMcpStore mcpStore, IAiAgentSubAgentStore subAgentStore, IAiAgentSkillStore? skillStore = null)
    : IQueryHandler<GetSysAiAgentVersionsQuery, IReadOnlyList<SysAiAgentVersionVo>>
{
    public async ValueTask<IReadOnlyList<SysAiAgentVersionVo>> Handle(GetSysAiAgentVersionsQuery query,
        CancellationToken cancellationToken)
    {
        var rows = await fsql.Select<SysAiAgentVersion>().Where(a => a.AgentId == query.AgentId)
            .OrderByDescending(a => a.VersionNo).ToListAsync(cancellationToken);
        return await SysAiAssetMapper.ToVersionVosAsync(knowledgeStore, mcpStore, subAgentStore, skillStore, rows,
            cancellationToken);
    }
}

public sealed class GetSysAiAgentVersionQueryHandler(IFreeSql fsql, IAiAgentKnowledgeStore knowledgeStore,
    IAiAgentMcpStore mcpStore, IAiAgentSubAgentStore subAgentStore, IAiAgentSkillStore? skillStore = null)
    : IQueryHandler<GetSysAiAgentVersionQuery, SysAiAgentVersionVo?>
{
    public async ValueTask<SysAiAgentVersionVo?> Handle(GetSysAiAgentVersionQuery query,
        CancellationToken cancellationToken)
    {
        var row = await fsql.Select<SysAiAgentVersion>().Where(a => a.Id == query.Id).FirstAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }
        var items = await SysAiAssetMapper.ToVersionVosAsync(knowledgeStore, mcpStore, subAgentStore, skillStore, [row],
            cancellationToken);
        return items[0];
    }
}

public sealed class GetSysAiAgentVersionCompareQueryHandler(IFreeSql fsql, IAiAgentKnowledgeStore knowledgeStore,
    IAiAgentMcpStore mcpStore, IAiAgentSubAgentStore subAgentStore, IAiAgentSkillStore? skillStore = null)
: IQueryHandler<GetSysAiAgentVersionCompareQuery, SysAiAgentVersionCompareResult>
{
    public async ValueTask<SysAiAgentVersionCompareResult> Handle(GetSysAiAgentVersionCompareQuery query,
        CancellationToken cancellationToken)
    {
        var baseVersion = await fsql.Select<SysAiAgentVersion>()
            .Where(version => version.Id == query.BaseVersionId).FirstAsync(cancellationToken);
        var targetVersion = await fsql.Select<SysAiAgentVersion>()
            .Where(version => version.Id == query.TargetVersionId).FirstAsync(cancellationToken);
        if (baseVersion is null || targetVersion is null)
        {
            throw new ServiceException("对比的智能体版本不存在");
        }
        if (baseVersion.AgentId != targetVersion.AgentId)
        {
            throw new ServiceException("只能对比同一智能体的版本");
        }

        var baseKnowledgeIds = await knowledgeStore.GetIdsAsync(baseVersion.Id, cancellationToken);
        var targetKnowledgeIds = await knowledgeStore.GetIdsAsync(targetVersion.Id, cancellationToken);
        var baseMcpServerIds = await mcpStore.GetServerIdsAsync(baseVersion.Id, cancellationToken);
        var targetMcpServerIds = await mcpStore.GetServerIdsAsync(targetVersion.Id, cancellationToken);
        var baseSubAgentIds = await subAgentStore.GetSubAgentIdsAsync(baseVersion.Id, cancellationToken);
        var targetSubAgentIds = await subAgentStore.GetSubAgentIdsAsync(targetVersion.Id, cancellationToken);
        var baseSkillBindings = skillStore is null
            ? []
            : await skillStore.GetBindingsAsync(baseVersion.Id, cancellationToken);
        var targetSkillBindings = skillStore is null
            ? []
            : await skillStore.GetBindingsAsync(targetVersion.Id, cancellationToken);
        return new SysAiAgentVersionCompareResult(
            baseVersion.Id,
            baseVersion.VersionNo,
            baseVersion.ConfigHash,
            targetVersion.Id,
            targetVersion.VersionNo,
            targetVersion.ConfigHash,
            AiAgentConfigComparer.CompareVersions(baseVersion.ConfigJson, targetVersion.ConfigJson,
                baseKnowledgeIds, targetKnowledgeIds,
                baseMcpServerIds.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray(),
                targetMcpServerIds.Select(id => id.ToString(CultureInfo.InvariantCulture)).ToArray(),
                baseSubAgentIds, targetSubAgentIds,
                baseSkillBindings.Select(binding => binding.SkillPackageId).ToArray(),
                targetSkillBindings.Select(binding => binding.SkillPackageId).ToArray()));
    }
}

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
            DraftVersionId = draft?.Id,
            PublishedVersionId = published?.Id,
            PublishedVersionNo = published?.VersionNo,
            Version = entity.Version,
            CreateTime = entity.CreateTime,
            UpdateTime = entity.UpdateTime
        };
    }

    public static async Task<IReadOnlyList<SysAiAgentVersionVo>> ToVersionVosAsync(IAiAgentKnowledgeStore knowledgeStore,
        IAiAgentMcpStore mcpStore, IAiAgentSubAgentStore subAgentStore, IAiAgentSkillStore? skillStore,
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
        var skillRefs = skillStore is null
            ? new Dictionary<long, IReadOnlyList<AiAgentSkillBinding>>()
            : await skillStore.GetBindingsByVersionsAsync(versionIds, cancellationToken);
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
            SkillPackageIds = skillRefs.TryGetValue(row.Id, out var skillBindings)
                ? skillBindings.Select(binding => binding.SkillPackageId).ToArray() : [],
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

/// <summary>发布体检：与发布命令共用 AiAgentPublishValidator，只返回诊断。</summary>
public sealed class GetAiAgentPublishCheckQueryHandler(
    ISysAiAgentRepository repository,
    AiAgentPublishValidator validator)
    : IQueryHandler<GetAiAgentPublishCheckQuery, AiAgentPublishCheckResult>
{
    public async ValueTask<AiAgentPublishCheckResult> Handle(GetAiAgentPublishCheckQuery query,
        CancellationToken cancellationToken)
    {
        var agent = await repository.GetAsync(query.AgentId, cancellationToken)
                    ?? throw new ServiceException("智能体不存在");
        var version = await repository.GetVersionAsync(query.AgentVersionId, cancellationToken)
                      ?? throw new ServiceException("智能体版本不存在");
        if (version.AgentId != agent.Id)
        {
            throw new ServiceException("智能体版本不属于当前智能体");
        }
        if (version.Status != SysAiAgentVersion.Draft)
        {
            return new AiAgentPublishCheckResult(
                [new AiAgentPublishIssue("version_not_draft", AiAgentPublishIssueLevels.Blocking, "只有草稿版本可以发布")]);
        }
        try
        {
            return (await validator.ValidateAsync(agent, version, cancellationToken)).Check;
        }
        catch (ServiceException ex)
        {
            return new AiAgentPublishCheckResult(
                [new AiAgentPublishIssue("config_invalid", AiAgentPublishIssueLevels.Blocking, ex.Message)]);
        }
    }
}
