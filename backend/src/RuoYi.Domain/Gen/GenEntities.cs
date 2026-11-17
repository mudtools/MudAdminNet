using RuoYi.Domain.Common;

namespace RuoYi.Domain.Gen;

/// <summary>代码生成业务表（gen_table）</summary>
public class GenTable : AuditableEntity
{
    /// <summary>编号</summary>
    public long TableId { get; set; }

    /// <summary>数据源名称</summary>
    public string? DataName { get; set; } = string.Empty;

    /// <summary>表名称</summary>
    public string? TableName { get; set; } = string.Empty;

    /// <summary>表描述</summary>
    public string? TableComment { get; set; } = string.Empty;

    /// <summary>实体类名称</summary>
    public string? ClassName { get; set; } = string.Empty;

    /// <summary>使用的模板（crud单表操作 tree树表操作）</summary>
    public string? TplCategory { get; set; } = "crud";

    /// <summary>前端模板类型，对应 vm 下的模板目录</summary>
    public string? FrontendType { get; set; } = "vue";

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

    /// <summary>生成代码方式（0zip压缩包 1自定义路径）</summary>
    public string? GenType { get; set; } = "0";

    /// <summary>生成路径（不填默认项目路径）</summary>
    public string? GenPath { get; set; } = "/";

    /// <summary>其它生成选项</summary>
    public string? Options { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}

/// <summary>代码生成业务表字段（gen_table_column）</summary>
public class GenTableColumn : AuditableEntity
{
    /// <summary>编号</summary>
    public long ColumnId { get; set; }

    /// <summary>归属表编号</summary>
    public long? TableId { get; set; }

    /// <summary>列名称</summary>
    public string? ColumnName { get; set; }

    /// <summary>列描述</summary>
    public string? ColumnComment { get; set; }

    /// <summary>列类型</summary>
    public string? ColumnType { get; set; }

    /// <summary>JAVA类型（映射为 C# 类型，模板改写）</summary>
    public string? JavaType { get; set; }

    /// <summary>JAVA字段名</summary>
    public string? JavaField { get; set; }

    /// <summary>是否主键（1是）</summary>
    public string? IsPk { get; set; }

    /// <summary>是否自增（1是）</summary>
    public string? IsIncrement { get; set; }

    /// <summary>是否必填（1是）</summary>
    public string? IsRequired { get; set; }

    /// <summary>是否为插入字段（1是）</summary>
    public string? IsInsert { get; set; }

    /// <summary>是否编辑字段（1是）</summary>
    public string? IsEdit { get; set; }

    /// <summary>是否列表字段（1是）</summary>
    public string? IsList { get; set; }

    /// <summary>是否查询字段（1是）</summary>
    public string? IsQuery { get; set; }

    /// <summary>查询方式（等于、不等于、大于、小于、范围）</summary>
    public string? QueryType { get; set; } = "EQ";

    /// <summary>显示类型（文本框、文本域、下拉框、复选框、单选框、日期控件）</summary>
    public string? HtmlType { get; set; }

    /// <summary>字典类型</summary>
    public string? DictType { get; set; } = string.Empty;

    /// <summary>排序</summary>
    public int? Sort { get; set; }
}