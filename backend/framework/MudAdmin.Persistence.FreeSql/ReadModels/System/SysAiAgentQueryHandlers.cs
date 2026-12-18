using FreeSql;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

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
