using FreeSql;
using RuoYi.Api.Contracts.Dtos.Tool;
using RuoYi.Api.Contracts.Querying;
using RuoYi.Application.Tool;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Infrastructure.ReadModels.Tool;

/// <summary>
/// 数据库表清单 Handler（对应源 GenTableServiceImpl.selectDbTableList）：
/// 通过 FreeSql DbFirst 读取当前库的表名/注释（跨 MySQL/SQLServer/PostgreSQL/Oracle 一致），
/// 过滤与分页在内存完成——表数量级为百级，避免依赖各库 information_schema 方言差异。
/// </summary>
public sealed class GetGenDbTableListQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetGenDbTableListQuery, PageResult<GenTableDbVo>>
{
    public ValueTask<PageResult<GenTableDbVo>> Handle(GetGenDbTableListQuery query, CancellationToken ct)
    {
        var tables = fsql.DbFirst.GetTablesByDatabase()
            .Select(a => new GenTableDbVo
            {
                TableName = a.Name,
                TableComment = a.Comment,
                CreateTime = null,
                UpdateTime = null
            })
            .Where(a => Matches(a, query.TableName, query.TableComment))
            .OrderBy(a => a.TableName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var pageRequest = PageRequest.Of(query.Page);
        var rows = tables
            .Skip((pageRequest.PageNum - 1) * pageRequest.PageSize)
            .Take(pageRequest.PageSize)
            .ToList();

        return ValueTask.FromResult(PageResult<GenTableDbVo>.Build(rows, tables.Count));
    }

    /// <summary>表名/表注释模糊匹配（空条件不参与过滤）</summary>
    private static bool Matches(GenTableDbVo table, string? tableName, string? tableComment)
    {
        if (!string.IsNullOrWhiteSpace(tableName)
            && table.TableName?.Contains(tableName.Trim(), StringComparison.OrdinalIgnoreCase) != true)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(tableComment)
            && table.TableComment?.Contains(tableComment.Trim(), StringComparison.OrdinalIgnoreCase) != true)
        {
            return false;
        }

        return true;
    }
}
