namespace MudAdmin.Api.Contracts.Dtos.Tool;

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
