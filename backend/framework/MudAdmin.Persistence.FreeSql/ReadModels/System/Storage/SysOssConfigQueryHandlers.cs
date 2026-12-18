using FreeSql;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>对象存储配置分页 Handler（默认 oss_config_id 升序）</summary>
public sealed class GetSysOssConfigPageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysOssConfigPageQuery, PageResult<SysOssConfigVo>>
{
    public async ValueTask<PageResult<SysOssConfigVo>> Handle(GetSysOssConfigPageQuery query, CancellationToken cancellationToken)
    {
        var select = fsql.Select<SysOssConfig>()
            .WhereIf(!string.IsNullOrEmpty(query.ConfigKey), a => a.ConfigKey == query.ConfigKey)
            .WhereIf(!string.IsNullOrEmpty(query.BucketName), a => a.BucketName!.Contains(query.BucketName!))
            .WhereIf(!string.IsNullOrEmpty(query.Status), a => a.Status == query.Status)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                (a.ConfigKey != null && a.ConfigKey.Contains(query.Keyword!)) ||
                a.BucketName!.Contains(query.Keyword!) ||
                a.Domain!.Contains(query.Keyword!));

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        var entities = await select.OrderBy(a => a.OssConfigId)
            .Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(cancellationToken);

        return PageResult.Build(entities.Select(SysOssQueries.Map).ToList(), total);
    }
}

/// <summary>对象存储配置详情 Handler</summary>
public sealed class GetSysOssConfigQueryHandler(IFreeSql fsql) : IQueryHandler<GetSysOssConfigQuery, SysOssConfigVo?>
{
    public async ValueTask<SysOssConfigVo?> Handle(GetSysOssConfigQuery query, CancellationToken cancellationToken)
    {
        var entity = await fsql.Select<SysOssConfig>()
            .Where(a => a.OssConfigId == query.OssConfigId)
            .FirstAsync(cancellationToken);

        return entity is null ? null : SysOssQueries.Map(entity);
    }
}
