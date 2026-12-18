using FreeSql;
using Mediator;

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
