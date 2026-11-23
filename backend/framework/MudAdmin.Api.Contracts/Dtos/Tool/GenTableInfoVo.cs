namespace MudAdmin.Api.Contracts.Dtos.Tool;

/// <summary>
/// 表与字段信息包装（对应源 getInfo 返回的 Map{info, rows}）：
/// info 为表配置（含列定义），rows 为字段列表（前端独立使用）。
/// </summary>
public class GenTableInfoVo
{
    /// <summary>表配置信息</summary>
    public GenTableVo? Info { get; set; }

    /// <summary>字段列表（按 sort 升序）</summary>
    public List<GenTableColumnVo> Rows { get; set; } = [];
}
