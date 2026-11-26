using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>提示词分页与详情读模型。</summary>
public sealed class GetSysAiPromptPageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysAiPromptPageQuery, PageResult<SysAiPromptVo>>
{
    public async ValueTask<PageResult<SysAiPromptVo>> Handle(GetSysAiPromptPageQuery query,
        CancellationToken cancellationToken)
    {
        var filter = query.Query;
        var select = fsql.Select<SysAiPrompt>()
            .WhereIf(!string.IsNullOrWhiteSpace(filter.PromptKey), a => a.PromptKey.Contains(filter.PromptKey!))
            .WhereIf(!string.IsNullOrWhiteSpace(filter.Name), a => a.Name.Contains(filter.Name!))
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.PromptKey.Contains(query.Keyword!) || a.Name.Contains(query.Keyword!));
        var page = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);
        var rows = await select.OrderByDescending(a => a.UpdateTime).OrderBy(a => a.Id)
            .Page(page.PageNum, page.PageSize).ToListAsync(cancellationToken);
        return PageResult.Build(rows.Select(SysAiAssetMapper.ToPromptVo).ToList(), total);
    }
}

public sealed class GetSysAiPromptQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysAiPromptQuery, SysAiPromptVo?>
{
    public async ValueTask<SysAiPromptVo?> Handle(GetSysAiPromptQuery query, CancellationToken cancellationToken)
    {
        var entity = await fsql.Select<SysAiPrompt>().Where(a => a.Id == query.Id).FirstAsync(cancellationToken);
        return entity is null ? null : SysAiAssetMapper.ToPromptVo(entity);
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

/// <summary>版本列表/详情读模型；知识 ID 只从归一关系表回填。</summary>
public sealed class GetSysAiAgentVersionsQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysAiAgentVersionsQuery, IReadOnlyList<SysAiAgentVersionVo>>
{
    public async ValueTask<IReadOnlyList<SysAiAgentVersionVo>> Handle(GetSysAiAgentVersionsQuery query,
        CancellationToken cancellationToken)
    {
        var rows = await fsql.Select<SysAiAgentVersion>().Where(a => a.AgentId == query.AgentId)
            .OrderByDescending(a => a.VersionNo).ToListAsync(cancellationToken);
        return await SysAiAssetMapper.ToVersionVosAsync(fsql, rows, cancellationToken);
    }
}

public sealed class GetSysAiAgentVersionQueryHandler(IFreeSql fsql)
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
        var items = await SysAiAssetMapper.ToVersionVosAsync(fsql, [row], cancellationToken);
        return items[0];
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
        UpdateTime = entity.UpdateTime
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
            Status = entity.Status,
            IsBuiltIn = entity.IsBuiltIn,
            DraftVersionId = draft?.Id,
            PublishedVersionId = published?.Id,
            PublishedVersionNo = published?.VersionNo,
            Version = entity.Version,
            CreateTime = entity.CreateTime,
            UpdateTime = entity.UpdateTime
        };
    }

    public static async Task<IReadOnlyList<SysAiAgentVersionVo>> ToVersionVosAsync(IFreeSql fsql,
        IReadOnlyList<SysAiAgentVersion> rows, CancellationToken cancellationToken)
    {
        if (rows.Count == 0)
        {
            return [];
        }
        var ids = rows.Select(row => row.Id).ToArray();
        var refs = await fsql.Select<AgentKnowledgeRef>().Where(a => ids.Contains(a.AgentVersionId))
            .OrderBy(a => a.KnowledgeId).ToListAsync(cancellationToken);
        return rows.Select(row => new SysAiAgentVersionVo
        {
            Id = row.Id,
            AgentId = row.AgentId,
            VersionNo = row.VersionNo,
            Status = row.Status,
            ConfigJson = row.ConfigJson,
            ConfigHash = row.ConfigHash,
            PublishedAt = row.PublishedAt,
            KnowledgeIds = refs.Where(a => a.AgentVersionId == row.Id).Select(a => a.KnowledgeId).ToArray(),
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
