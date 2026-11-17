using RuoYi.Api.Contracts.Dtos.Tool;
using RuoYi.Api.Contracts.Querying;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Application.Tool;

// 代码生成（M4 WP 4.x）：读侧定义在应用层，实现位于 Infrastructure/ReadModels/Tool。

/// <summary>
/// 查询当前数据库可导入的表（对应源 GET /tool/gen/db/list）：
/// tableName / tableComment 模糊过滤，按表名升序。
/// </summary>
public sealed record GetGenDbTableListQuery(string? TableName, string? TableComment, PageQuery Page)
    : IQuery<PageResult<GenTableDbVo>>;

/// <summary>
/// 已导入表分页（对应源 GET /tool/gen/list）：
/// tableName / tableComment 模糊、创建时间区间；默认 table_id 降序（源端 order by create_time desc）。
/// </summary>
public sealed record GetGenTablePageQuery(PageQuery Page, string? TableName, string? TableComment,
    DateTime? BeginTime, DateTime? EndTime) : IQuery<PageResult<GenTableVo>>;

/// <summary>表详情（对应源 GET /tool/gen/{tableId}；含列定义，供生成配置页回显）</summary>
public sealed record GetGenTableQuery(long TableId) : IQuery<GenTableVo?>;
