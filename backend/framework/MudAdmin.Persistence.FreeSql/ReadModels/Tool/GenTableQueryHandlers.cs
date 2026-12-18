using FreeSql;
using MudAdmin.Api.Contracts.Dtos.Tool;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.Tool;
using MudAdmin.Domain.Tool;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Tool;

/// <summary>已导入表分页 Handler（order by update_time desc）</summary>
public sealed class GetGenTablePageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetGenTablePageQuery, PageResult<GenTableVo>>
{
    public async ValueTask<PageResult<GenTableVo>> Handle(GetGenTablePageQuery query, CancellationToken cancellationToken)
    {
        var select = fsql.Select<GenTable>()
            .WhereIf(!string.IsNullOrEmpty(query.TableName), a => a.TableName!.Contains(query.TableName!))
            .WhereIf(!string.IsNullOrEmpty(query.TableComment), a => a.TableComment!.Contains(query.TableComment!))
            .WhereIf(!string.IsNullOrWhiteSpace(query.Keyword), a =>
                a.TableName!.Contains(query.Keyword!) ||
                a.TableComment!.Contains(query.Keyword!) ||
                a.ClassName!.Contains(query.Keyword!) ||
                a.FunctionName!.Contains(query.Keyword!))
            .WhereIf(query.BeginTime.HasValue, a => a.CreateTime >= query.BeginTime)
            .WhereIf(query.EndTime.HasValue, a => a.CreateTime < query.EndTime);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);

        // 源端 order by update_time desc；更新时间缺失时回落创建时间
        var entities = await select
            .OrderByDescending(a => a.UpdateTime)
            .OrderByDescending(a => a.CreateTime)
            .Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(cancellationToken);

        return PageResult.Build(entities.Select(a => GenTableMapper.Map(a, includeColumns: false)).ToList(),
            total);
    }
}

/// <summary>表与字段详情 Handler（返回 {info, rows} 包装）</summary>
public sealed class GetGenTableQueryHandler(IFreeSql fsql) : IQueryHandler<GetGenTableQuery, GenTableInfoVo?>
{
    public async ValueTask<GenTableInfoVo?> Handle(GetGenTableQuery query, CancellationToken cancellationToken)
    {
        var table = await fsql.Select<GenTable>().Where(a => a.TableId == query.TableId).FirstAsync(cancellationToken);
        if (table is null)
        {
            return null;
        }

        var columns = await fsql.Select<GenTableColumn>()
            .Where(a => a.TableId == query.TableId)
            .OrderBy(a => a.Sort)
            .ToListAsync(cancellationToken);
        table.SetColumns(columns);

        return new GenTableInfoVo
        {
            Info = GenTableMapper.Map(table, includeColumns: true),
            Rows = columns.Select(GenTableMapper.MapColumn).ToList()
        };
    }
}

/// <summary>字段列表 Handler（按 sort 升序的全量列，包成 PageResult）</summary>
public sealed class GetGenTableColumnListQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetGenTableColumnListQuery, PageResult<GenTableColumnVo>>
{
    public async ValueTask<PageResult<GenTableColumnVo>> Handle(GetGenTableColumnListQuery query, CancellationToken cancellationToken)
    {
        var columns = await fsql.Select<GenTableColumn>()
            .Where(a => a.TableId == query.TableId)
            .OrderBy(a => a.Sort)
            .ToListAsync(cancellationToken);

        return PageResult.Build(columns.Select(GenTableMapper.MapColumn).ToList());
    }
}
