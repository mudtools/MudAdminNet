namespace RuoYi.Api.Contracts.Dtos.Tool;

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

/// <summary>代码生成表视图（对应源 GenTableVo：表配置 + 列定义）</summary>
public class GenTableVo
{
    /// <summary>编号</summary>
    public long TableId { get; set; }

    /// <summary>数据源名称（默认 master）</summary>
    public string? DataName { get; set; }

    /// <summary>表名称</summary>
    public string? TableName { get; set; }

    /// <summary>表描述</summary>
    public string? TableComment { get; set; }

    /// <summary>实体类名称</summary>
    public string? ClassName { get; set; }

    /// <summary>使用的模板（crud/tree）</summary>
    public string? TplCategory { get; set; }

    /// <summary>前端模板类型</summary>
    public string? FrontendType { get; set; }

    /// <summary>生成包路径</summary>
    public string? PackageName { get; set; }

    /// <summary>生成模块名</summary>
    public string? ModuleName { get; set; }

    /// <summary>生成业务名</summary>
    public string? BusinessName { get; set; }

    /// <summary>生成功能名</summary>
    public string? FunctionName { get; set; }

    /// <summary>生成功能作者</summary>
    public string? FunctionAuthor { get; set; }

    /// <summary>生成代码方式（0zip 1自定义）</summary>
    public string? GenType { get; set; }

    /// <summary>生成路径</summary>
    public string? GenPath { get; set; }

    /// <summary>其它生成选项（JSON）</summary>
    public string? Options { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }

    /// <summary>创建时间</summary>
    public DateTime? CreateTime { get; set; }

    /// <summary>更新时间</summary>
    public DateTime? UpdateTime { get; set; }

    /// <summary>列定义</summary>
    public List<GenTableColumnVo> Columns { get; set; } = [];
}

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
