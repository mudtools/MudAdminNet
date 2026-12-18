using FreeSql;
using Mediator;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 字典数据分页 Handler
/// 排序号等值、标签模糊、类型等值；默认按 dict_sort + dict_code 升序（源 buildQueryWrapper orderByAsc）+ 前端排序列叠加。
/// </summary>
public sealed class GetSysDictDataPageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysDictDataPageQuery, PageResult<SysDictDataVo>>
{
    public async ValueTask<PageResult<SysDictDataVo>> Handle(GetSysDictDataPageQuery query, CancellationToken cancellationToken)
    {
        var select = fsql.Select<SysDictData>()
            .WhereIf(query.DictSort.HasValue, a => a.DictSort == query.DictSort)
            .WhereIf(!string.IsNullOrEmpty(query.DictLabel), a => a.DictLabel!.Contains(query.DictLabel!))
            .WhereIf(!string.IsNullOrEmpty(query.DictType), a => a.DictType == query.DictType)
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.DictLabel!.Contains(query.Keyword!) ||
                a.DictValue!.Contains(query.Keyword!) ||
                a.DictType!.Contains(query.Keyword!) ||
                a.Remark!.Contains(query.Keyword!));

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        select = select.OrderBy(a => a.DictSort).OrderBy(a => a.DictCode);
        foreach (var order in OrderByMapper.Map<SysDictData>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new SysDictDataVo
            {
                DictCode = a.DictCode,
                DictSort = a.DictSort,
                DictLabel = a.DictLabel,
                DictValue = a.DictValue,
                DictType = a.DictType,
                CssClass = a.CssClass,
                ListClass = a.ListClass,
                IsDefault = a.IsDefault,
                Remark = a.Remark,
                CreateTime = a.CreateTime
            }, cancellationToken);

        return PageResult.Build(rows, total);
    }
}

/// <summary>字典数据详情 Handler</summary>
public sealed class GetSysDictDataQueryHandler(IFreeSql fsql) : IQueryHandler<GetSysDictDataQuery, SysDictDataVo?>
{
    public async ValueTask<SysDictDataVo?> Handle(GetSysDictDataQuery query, CancellationToken cancellationToken)
    {
        var entity = await fsql.Select<SysDictData>().Where(a => a.DictCode == query.DictCode).FirstAsync(cancellationToken);
        if (entity is null)
        {
            return null;
        }

        return new SysDictDataVo
        {
            DictCode = entity.DictCode,
            DictSort = entity.DictSort,
            DictLabel = entity.DictLabel,
            DictValue = entity.DictValue,
            DictType = entity.DictType,
            CssClass = entity.CssClass,
            ListClass = entity.ListClass,
            IsDefault = entity.IsDefault,
            Remark = entity.Remark,
            CreateTime = entity.CreateTime
        };
    }
}
