using FreeSql;
using MudAdmin.Api.Contracts.Dtos.Tool;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.Tool;
using MudAdmin.Domain.Tool;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Tool;

/// <summary>
/// 数据库表清单 Handler（对应源 GenTableServiceImpl.selectPageDbTableList）：
/// 通过 FreeSql DbFirst 读取当前库的表名/注释，忽略系统前缀表（sai_/sj_/flow_/gen_）与已导入表，
/// 过滤与分页在内存完成（表数量级为百级）。
/// </summary>
public sealed class GetGenDbTableListQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetGenDbTableListQuery, PageResult<GenTableDbVo>>
{
    /// <summary>系统前缀表（源 GenTableServiceImpl.TABLE_IGNORE），代码生成场景默认不可见</summary>
    private static readonly string[] IgnoredPrefixes = ["sai_", "sj_", "flow_", "gen_"];

    public async ValueTask<PageResult<GenTableDbVo>> Handle(GetGenDbTableListQuery query, CancellationToken cancellationToken)
    {
        // 已导入表清单（单数据源；避免重复导入入口仍可见）
        var importedTables = await fsql.Select<GenTable>().ToListAsync(cancellationToken);
        var importedNames = importedTables.Select(a => a.TableName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var tables = fsql.DbFirst.GetTablesByDatabase()
            .Where(a => !IsIgnored(a.Name))
            .Where(a => !importedNames.Contains(a.Name))
            .Select(a => new GenTableDbVo { TableName = a.Name, TableComment = a.Comment })
            .Where(a => Contains(a.TableName, query.TableName) && Contains(a.TableComment, query.TableComment))
            .Where(a => string.IsNullOrWhiteSpace(query.Keyword) ||
                        Contains(a.TableName, query.Keyword) ||
                        Contains(a.TableComment, query.Keyword))
            .OrderBy(a => a.TableName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var pageRequest = PageRequest.Of(query.Page);
        var rows = tables
            .Skip((pageRequest.PageNum - 1) * pageRequest.PageSize)
            .Take(pageRequest.PageSize)
            .ToList();

        return PageResult.Build(rows, tables.Count);
    }

    /// <summary>系统前缀判断（大小写不敏感）</summary>
    private static bool IsIgnored(string tableName)
        => IgnoredPrefixes.Any(prefix => tableName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    /// <summary>模糊匹配（空条件不参与过滤）</summary>
    private static bool Contains(string? value, string? keyword)
        => string.IsNullOrWhiteSpace(keyword)
           || value?.Contains(keyword.Trim(), StringComparison.OrdinalIgnoreCase) == true;
}

/// <summary>已导入表分页 Handler（对应源 selectPageGenTableList：order by update_time desc）</summary>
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

/// <summary>表与字段详情 Handler（对应源 selectGenTableById：返回 {info, rows} 包装）</summary>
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

/// <summary>字段列表 Handler（对应源 columnList：按 sort 升序的全量列，包成 PageResult）</summary>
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

/// <summary>
/// 数据源名称列表 Handler（对应源 DataBaseHelper.getDataSourceNameList）。
/// 当前为单数据源实现：固定返回主库名称 master。
/// </summary>
public sealed class GetGenDataNamesQueryHandler : IQueryHandler<GetGenDataNamesQuery, IReadOnlyList<string>>
{
    public ValueTask<IReadOnlyList<string>> Handle(GetGenDataNamesQuery query, CancellationToken cancellationToken)
        => ValueTask.FromResult<IReadOnlyList<string>>(["master"]);
}

/// <summary>实体 → 视图（列表不返回列，详情返回列）</summary>
internal static class GenTableMapper
{
    public static GenTableVo Map(GenTable a, bool includeColumns) => new()
    {
        TableId = a.TableId,
        DataName = a.DataName,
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
        UpdateTime = a.UpdateTime,
        Columns = includeColumns
            ? a.Columns.Select(MapColumn).ToList()
            : []
    };

    public static GenTableColumnVo MapColumn(GenTableColumn c) => new()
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
    };
}