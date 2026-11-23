namespace MudAdmin.Api.Contracts.Dtos.Tool;

/// <summary>
/// 数据库表信息（对应源 GET /tool/gen/db/list 的行：表名/表注释/创建/更新时间）。
/// 仅暴露代码生成需要的元数据，不含列结构（列结构在 importTable 时落 gen_table_column）。
/// </summary>
public class GenTableDbVo
{
    /// <summary>表名称</summary>
    public string? TableName { get; set; }

    /// <summary>表描述（注释）</summary>
    public string? TableComment { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>更新时间</summary>
    public DateTime? UpdateTime { get; set; }
}
