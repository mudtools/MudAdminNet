using FreeSql;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// OSS 文件分页 Handler（默认 oss_id 降序）。
/// 可见范围由系统参数 <c>sys.oss.previewListResource</c> 控制：false 时只返回本人上传的资源
/// （源端同名开关语义）；参数缺失或为 true 时保持"返回全部"。
/// </summary>
public sealed class GetSysOssPageQueryHandler(
    IFreeSql fsql,
    ISysConfigRepository configRepository,
    ICurrentUser currentUser)
    : IQueryHandler<GetSysOssPageQuery, PageResult<SysOssVo>>
{
    /// <summary>OSS 列表可见范围开关</summary>
    public const string PreviewListResourceConfigKey = "sys.oss.previewListResource";

    public async ValueTask<PageResult<SysOssVo>> Handle(GetSysOssPageQuery query, CancellationToken cancellationToken)
    {
        var previewAll = await PreviewAllAsync(configRepository, cancellationToken);

        var select = fsql.Select<SysOss>()
            .Where(a => !a.FileName.StartsWith(DocumentFileStore.PrivateObjectPrefix))
            .WhereIf(!previewAll, a => a.CreateBy == currentUser.UserId)
            .WhereIf(!string.IsNullOrEmpty(query.FileName), a => a.FileName.Contains(query.FileName!))
            .WhereIf(!string.IsNullOrEmpty(query.OriginalName), a => a.OriginalName.Contains(query.OriginalName!))
            .WhereIf(!string.IsNullOrEmpty(query.Service), a => a.Service == query.Service)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.FileName.Contains(query.Keyword!) ||
                a.OriginalName.Contains(query.Keyword!))
            .WhereIf(query.BeginTime.HasValue, a => a.CreateTime >= query.BeginTime)
            .WhereIf(query.EndTime.HasValue, a => a.CreateTime < query.EndTime);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        select = select.OrderByDescending(a => a.OssId);
        foreach (var order in OrderByMapper.Map<SysOss>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(cancellationToken);

        return PageResult.Build(rows.Select(SysOssQueries.Map).ToList(), total);
    }

    /// <summary>读取预览列表范围开关：参数缺失视为"全部可见"（与源端默认一致）</summary>
    private static async ValueTask<bool> PreviewAllAsync(ISysConfigRepository repository, CancellationToken cancellationToken)
    {
        var config = await repository.GetByKeyAsync(PreviewListResourceConfigKey, cancellationToken);
        return config is null
               || !string.Equals(config.ConfigValue, "false", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>按 ID 批量查询 Handler（预览列表按主键回显）</summary>
public sealed class GetSysOssByIdsQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysOssByIdsQuery, IReadOnlyList<SysOssVo>>
{
    public async ValueTask<IReadOnlyList<SysOssVo>> Handle(GetSysOssByIdsQuery query, CancellationToken cancellationToken)
    {
        if (query.OssIds.Length == 0)
        {
            return [];
        }

        var rows = await fsql.Select<SysOss>()
            .Where(a => query.OssIds.Contains(a.OssId))
            .Where(a => !a.FileName.StartsWith(DocumentFileStore.PrivateObjectPrefix))
            .OrderBy(a => a.OssId)
            .ToListAsync(cancellationToken);
        return rows.Select(SysOssQueries.Map).ToList();
    }
}
