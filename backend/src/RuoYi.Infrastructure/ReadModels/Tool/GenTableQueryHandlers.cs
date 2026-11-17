using FreeSql;
using RuoYi.Api.Contracts.Dtos.Tool;
using RuoYi.Api.Contracts.Querying;
using RuoYi.Application.Tool;
using RuoYi.Domain.Tool;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Infrastructure.ReadModels.Tool;

/// <summary>
/// 数据库表清单 Handler（对应源 GenTableServiceImpl.selectDbTableList）：
/// 通过 FreeSql DbFirst 读取当前库的表名/注释，过滤与分页在内存完成（表数量级为百级）。
/// </summary>
public sealed class GetGenDbTableListQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetGenDbTableListQuery, PageResult<GenTableDbVo>>
{
    public ValueTask<PageResult<GenTableDbVo>> Handle(GetGenDbTableListQuery query, CancellationToken ct)
    {
        var tables = fsql.DbFirst.GetTablesByDatabase()
            .Select(a => new GenTableDbVo { TableName = a.Name, TableComment = a.Comment })
            .Where(a => Contains(a.TableName, query.TableName) && Contains(a.TableComment, query.TableComment))
            .OrderBy(a => a.TableName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var pageRequest = PageRequest.Of(query.Page);
        var rows = tables
            .Skip((pageRequest.PageNum - 1) * pageRequest.PageSize)
            .Take(pageRequest.PageSize)
            .ToList();

        return ValueTask.FromResult(PageResult<GenTableDbVo>.Build(rows, tables.Count));
    }

    /// <summary>模糊匹配（空条件不参与过滤）</summary>
    private static bool Contains(string? value, string? keyword)
        => string.IsNullOrWhiteSpace(keyword)
           || value?.Contains(keyword.Trim(), StringComparison.OrdinalIgnoreCase) == true;
}

/// <summary>已导入表分页 Handler（对应源 selectPageTableList：默认 table_id 降序）</summary>
public sealed class GetGenTablePageQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetGenTablePageQuery, PageResult<GenTableVo>>
{
    public async ValueTask<PageResult<GenTableVo>> Handle(GetGenTablePageQuery query, CancellationToken ct)
    {
        var select = fsql.Select<GenTable>()
            .WhereIf(!string.IsNullOrEmpty(query.TableName), a => a.TableName.Contains(query.TableName!))
            .WhereIf(!string.IsNullOrEmpty(query.TableComment), a => a.TableComment!.Contains(query.TableComment!))
            .WhereIf(query.BeginTime.HasValue, a => a.CreateTime >= query.BeginTime)
            .WhereIf(query.EndTime.HasValue, a => a.CreateTime <= query.EndTime);

        var pageRequest = PageRequest.Of(query.Page);
        var total = await select.CountAsync(ct);

        var entities = await select.OrderByDescending(a => a.TableId)
            .Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(ct);

        return PageResult<GenTableVo>.Build(entities.Select(a => GenTableMapper.Map(a, includeColumns: false)).ToList(),
            total);
    }
}

/// <summary>表详情 Handler（对应源 selectGenTableById：含列定义）</summary>
public sealed class GetGenTableQueryHandler(IFreeSql fsql) : IQueryHandler<GetGenTableQuery, GenTableVo?>
{
    public async ValueTask<GenTableVo?> Handle(GetGenTableQuery query, CancellationToken ct)
    {
        var table = await fsql.Select<GenTable>().Where(a => a.TableId == query.TableId).FirstAsync(ct);
        if (table is null)
        {
            return null;
        }

        var columns = await fsql.Select<GenTableColumn>()
            .Where(a => a.TableId == query.TableId)
            .OrderBy(a => a.Sort)
            .ToListAsync(ct);
        table.SetColumns(columns);

        return GenTableMapper.Map(table, includeColumns: true);
    }
}

/// <summary>实体 → 视图（列表不返回列，详情返回列）</summary>
internal static class GenTableMapper
{
    public static GenTableVo Map(GenTable a, bool includeColumns) => new()
    {
        TableId = a.TableId,
        TableName = a.TableName,
        TableComment = a.TableComment,
        ClassName = a.ClassName,
        TplCategory = a.TplCategory,
        FrontendType = a.FrontendType,
        PackageName = a.PackageName,
        ModuleName = a.ModuleName,
        BusinessName = a.BusinessName,
        FunctionName = a.FunctionName,
        FunctionAuthor = a.FunctionAuthor,
        GenType = a.GenType,
        GenPath = a.GenPath,
        Options = a.Options,
        Remark = a.Remark,
        CreateTime = a.CreateTime,
        Columns = includeColumns
            ? a.Columns.Select(c => new GenTableColumnVo
            {
                ColumnId = c.ColumnId,
                TableId = c.TableId,
                ColumnName = c.ColumnName,
                ColumnComment = c.ColumnComment,
                ColumnType = c.ColumnType,
                JavaType = c.JavaType,
                JavaField = c.JavaField,
                IsPk = c.IsPk,
                IsIncrement = c.IsIncrement,
                IsRequired = c.IsRequired,
                IsInsert = c.IsInsert,
                IsEdit = c.IsEdit,
                IsList = c.IsList,
                IsQuery = c.IsQuery,
                QueryType = c.QueryType,
                HtmlType = c.HtmlType,
                DictType = c.DictType,
                Sort = c.Sort
            }).ToList()
            : []
    };
}
