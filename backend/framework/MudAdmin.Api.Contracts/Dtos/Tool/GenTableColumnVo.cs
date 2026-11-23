namespace MudAdmin.Api.Contracts.Dtos.Tool;

/// <summary>代码生成字段视图（对应源 GenTableColumnVo）</summary>
public class GenTableColumnVo
{
    /// <summary>编号</summary>
    public long ColumnId { get; set; }

    /// <summary>归属表编号</summary>
    public long TableId { get; set; }

    /// <summary>列名称</summary>
    public string? ColumnName { get; set; }

    /// <summary>列描述</summary>
    public string? ColumnComment { get; set; }

    /// <summary>列类型</summary>
    public string? ColumnType { get; set; }

    /// <summary>目标类型（C#）</summary>
    public string? JavaType { get; set; }

    /// <summary>目标字段名（C# 属性）</summary>
    public string? JavaField { get; set; }

    /// <summary>是否主键</summary>
    public string? IsPk { get; set; }

    /// <summary>是否自增</summary>
    public string? IsIncrement { get; set; }

    /// <summary>是否必填</summary>
    public string? IsRequired { get; set; }

    /// <summary>是否插入</summary>
    public string? IsInsert { get; set; }

    /// <summary>是否编辑</summary>
    public string? IsEdit { get; set; }

    /// <summary>是否列表</summary>
    public string? IsList { get; set; }

    /// <summary>是否查询</summary>
    public string? IsQuery { get; set; }

    /// <summary>查询方式</summary>
    public string? QueryType { get; set; }

    /// <summary>显示类型</summary>
    public string? HtmlType { get; set; }

    /// <summary>字典类型</summary>
    public string? DictType { get; set; }

    /// <summary>排序</summary>
    public int? Sort { get; set; }
}
