using MudAdmin.Api.Contracts.Dtos.Tool;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.Tool;

// 代码生成（M4 WP 4.x）：读侧定义在应用层，实现位于 Infrastructure/ReadModels/Tool。

/// <summary>
/// 查询当前数据库可导入的表（对应源 GET /tool/gen/db/list）：
/// tableName / tableComment 模糊过滤，忽略系统前缀（sai_/sj_/flow_/gen_）与已导入表，按表名升序。
/// </summary>
public sealed record GetGenDbTableListQuery(string? TableName, string? TableComment, PageQuery Page,
    string? Keyword = null) : IQuery<PageResult<GenTableDbVo>>;

/// <summary>
/// 已导入表分页（对应源 GET /tool/gen/list）：
/// tableName / tableComment 模糊、创建时间区间；默认 update_time 降序（源端 order by update_time desc）。
/// </summary>
public sealed record GetGenTablePageQuery(PageQuery Page, string? TableName, string? TableComment,
    DateTime? BeginTime, DateTime? EndTime, string? Keyword) : IQuery<PageResult<GenTableVo>>;

/// <summary>
/// 表与字段详情（对应源 GET /tool/gen/{tableId}，返回 {info, rows} 包装）：
/// info 为表配置（含列定义），rows 为字段列表。
/// </summary>
public sealed record GetGenTableQuery(long TableId) : IQuery<GenTableInfoVo?>;

/// <summary>字段列表（对应源 GET /tool/gen/column/{tableId}：按 sort 升序的全量列）</summary>
public sealed record GetGenTableColumnListQuery(long TableId) : IQuery<PageResult<GenTableColumnVo>>;

/// <summary>
/// 数据源名称列表（对应源 GET /tool/gen/getDataNames 的 DataBaseHelper.getDataSourceNameList）。
/// 当前为单数据源实现，固定返回主库名称 database。
/// </summary>
public sealed record GetGenDataNamesQuery() : IQuery<IReadOnlyList<string>>;