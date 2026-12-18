using FreeSql;
using MudAdmin.Api.Contracts.Dtos.Tool;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.Tool;
using MudAdmin.Domain.Tool;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Tool;

/// <summary>
/// 数据库表清单 Handler
/// 通过 FreeSql DbFirst 读取当前库的表名/注释，忽略系统前缀表（sai_/sj_/flow_/gen_）与已导入表，
/// 过滤与分页在内存完成（表数量级为百级）。
/// </summary>
public sealed class GetGenDbTableListQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetGenDbTableListQuery, PageResult<GenTableDbVo>>
{
    /// <summary>系统前缀表（源 GenTableServiceImpl.TABLE_IGNORE），代码生成场景默认不可见</summary>
    private static readonly string[] IgnoredPrefixes = ["sai_", "sj_", "flow_", "gen_"];

    /// <summary>单页上限：表数量级为百级，避免前端传入超大 PageSize 拉全库</summary>
    private const int MaxPageSize = 500;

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
        // 偏移按 long 计算并夹紧：PageNum/PageSize 极大时 (PageNum-1)*PageSize 会整型溢出为负，Skip(负数) 静默回到第 1 页
        var offset = (int)Math.Min((long)(pageRequest.PageNum - 1) * pageRequest.PageSize, int.MaxValue);
        var rows = tables
            .Skip(offset)
            .Take(Math.Min(pageRequest.PageSize, MaxPageSize))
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
