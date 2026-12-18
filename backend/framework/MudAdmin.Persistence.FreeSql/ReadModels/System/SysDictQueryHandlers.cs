using FreeSql;
using Mediator;
using MudAdmin.Api.Contracts.Dictionaries;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

// 读侧（方案 B）：查询实现位于基础设施层，允许 ISelect→DTO 直出；应用层只保留 Query 定义。

/// <summary>
/// 字典类型分页 Handler
/// 名称/类型模糊、默认按 dict_id 升序（源 buildQueryWrapper orderByAsc(dict_id)）+ 前端排序列叠加。
/// 无数据权限（源端该列表无 @DataPermission）。
/// </summary>
public sealed class GetSysDictTypePageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetSysDictTypePageQuery, PageResult<SysDictTypeVo>>
{
    public async ValueTask<PageResult<SysDictTypeVo>> Handle(GetSysDictTypePageQuery query, CancellationToken cancellationToken)
    {
        var select = fsql.Select<SysDictType>()
            .WhereIf(!string.IsNullOrEmpty(query.DictName), a => a.DictName!.Contains(query.DictName!))
            .WhereIf(!string.IsNullOrEmpty(query.DictType), a => a.DictType!.Contains(query.DictType!))
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.DictName!.Contains(query.Keyword!) ||
                a.DictType!.Contains(query.Keyword!) ||
                a.Remark!.Contains(query.Keyword!));

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        select = select.OrderBy(a => a.DictId);
        foreach (var order in OrderByMapper.Map<SysDictType>(pageRequest))
        {
            select = select.OrderByPropertyName(order.Column, order.Ascending);
        }

        var rows = await select.Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(a => new SysDictTypeVo
            {
                DictId = a.DictId,
                DictName = a.DictName,
                DictType = a.DictType,
                Remark = a.Remark,
                CreateTime = a.CreateTime
            }, cancellationToken);

        // 仅统计当前页类型的数据条数，避免逐行查询与全表聚合
        var dictTypes = rows
            .Select(a => a.DictType)
            .Where(static type => !string.IsNullOrWhiteSpace(type))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var dataCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        if (dictTypes.Length > 0)
        {
            var grouped = await fsql.Select<SysDictData>()
                .Where(a => a.DictType != null && dictTypes.Contains(a.DictType))
                .GroupBy(a => a.DictType)
                .ToListAsync(g => new { DictType = g.Key, Count = g.Count() }, cancellationToken);
            foreach (var item in grouped)
            {
                if (item.DictType is not null)
                {
                    dataCounts[item.DictType] = (int)item.Count;
                }
            }
        }

        foreach (var row in rows)
        {
            row.DataCount = row.DictType is not null && dataCounts.TryGetValue(row.DictType, out var count)
                ? count
                : 0;
        }

        return PageResult.Build(rows, total);
    }
}

/// <summary>字典类型详情 Handler</summary>
public sealed class GetSysDictTypeQueryHandler(IFreeSql fsql) : IQueryHandler<GetSysDictTypeQuery, SysDictTypeVo?>
{
    public async ValueTask<SysDictTypeVo?> Handle(GetSysDictTypeQuery query, CancellationToken cancellationToken)
    {
        var entity = await fsql.Select<SysDictType>().Where(a => a.DictId == query.DictId).FirstAsync(cancellationToken);
        if (entity is null)
        {
            return null;
        }

        var dataCount = string.IsNullOrEmpty(entity.DictType)
            ? 0
            : (int)await fsql.Select<SysDictData>()
                .Where(a => a.DictType == entity.DictType)
                .CountAsync(cancellationToken);

        return new SysDictTypeVo
        {
            DictId = entity.DictId,
            DictName = entity.DictName,
            DictType = entity.DictType,
            Remark = entity.Remark,
            CreateTime = entity.CreateTime,
            DataCount = dataCount
        };
    }
}

/// <summary>字典类型下拉 Handler</summary>
public sealed class GetDictTypeOptionsQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetDictTypeOptionsQuery, IReadOnlyList<SysDictTypeVo>>
{
    public async ValueTask<IReadOnlyList<SysDictTypeVo>> Handle(GetDictTypeOptionsQuery query, CancellationToken cancellationToken)
        => await fsql.Select<SysDictType>()
            .OrderBy(a => a.DictId)
            .ToListAsync(a => new SysDictTypeVo
            {
                DictId = a.DictId,
                DictName = a.DictName,
                DictType = a.DictType,
                Remark = a.Remark,
                CreateTime = a.CreateTime
            }, cancellationToken);
}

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

/// <summary>
/// 按字典类型取字典数据 Handler
/// 委托 <see cref="IDictService"/>（缓存优先 → 库兜底 → 回填），无数据返回空列表。
/// </summary>
public sealed class GetDictDataByTypeQueryHandler(IDictService dictService)
    : IQueryHandler<GetDictDataByTypeQuery, IReadOnlyList<SysDictDataVo>>
{
    public async ValueTask<IReadOnlyList<SysDictDataVo>> Handle(GetDictDataByTypeQuery query, CancellationToken cancellationToken)
        => await dictService.GetDictDataByTypeAsync(query.DictType, cancellationToken);
}

/// <summary>
/// 按多个字典类型批量取字典数据 Handler
/// 委托 <see cref="IDictService"/>（缓存优先 → 批量回源 → 回填），按类型分组、空类型返回空列表。
/// </summary>
public sealed class GetDictDataByTypesQueryHandler(IDictService dictService)
    : IQueryHandler<GetDictDataByTypesQuery, IReadOnlyDictionary<string, IReadOnlyList<SysDictDataVo>>>
{
    public async ValueTask<IReadOnlyDictionary<string, IReadOnlyList<SysDictDataVo>>> Handle(
        GetDictDataByTypesQuery query, CancellationToken cancellationToken)
        => await dictService.GetDictDataByTypesAsync(query.DictTypes, cancellationToken);
}