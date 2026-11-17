using RuoYi.Api.Contracts.Dtos.Tool;
using RuoYi.Api.Contracts.Querying;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Application.Tool;

// 代码生成（M4 WP 4.x）：读侧定义在应用层，实现位于 Infrastructure/ReadModels/Tool。

/// <summary>
/// 查询当前数据库可导入的表（对应源 GET /tool/gen/db/list）：
/// tableName / tableComment 模糊过滤，按表名升序；已导入的表由调用方按 gen_table 过滤（后续 importTable 工作包）。
/// </summary>
public sealed record GetGenDbTableListQuery(string? TableName, string? TableComment, PageQuery Page)
    : IQuery<PageResult<GenTableDbVo>>;
