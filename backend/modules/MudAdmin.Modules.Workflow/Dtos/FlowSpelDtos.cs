using MudAdmin.SharedKernel.Excel;

namespace MudAdmin.Modules.Workflow.Dtos;

/// <summary>流程 SpEL 表达式视图对象（对应源 FlowSpelVo；字段与响应契约 1:1）</summary>
public class FlowSpelVo
{
    /// <summary>主键id</summary>
    [ExcelColumn("主键id", Order = 1)]
    public long Id { get; set; }

    /// <summary>组件名称</summary>
    [ExcelColumn("组件名称", Order = 2)]
    public string? ComponentName { get; set; }

    /// <summary>方法名</summary>
    [ExcelColumn("方法名", Order = 3)]
    public string? MethodName { get; set; }

    /// <summary>参数</summary>
    [ExcelColumn("参数", Order = 4)]
    public string? MethodParams { get; set; }

    /// <summary>预览spel值</summary>
    [ExcelColumn("预览spel值", Order = 5)]
    public string? ViewSpel { get; set; }

    /// <summary>状态（0正常 1停用）</summary>
    [ExcelColumn("状态", Order = 6, ReadConverterExp = "0=正常,1=停用")]
    public string? Status { get; set; }

    /// <summary>备注</summary>
    [ExcelColumn("备注", Order = 7)]
    public string? Remark { get; set; }

    /// <summary>创建时间</summary>
    [ExcelColumn("创建时间", Order = 8)]
    public DateTime? CreateTime { get; set; }
}

/// <summary>流程 SpEL 表达式业务对象（对应源 FlowSpelBo：筛选条件 + 新增/修改表单）</summary>
public class FlowSpelBo
{
    /// <summary>主键id（编辑必填）</summary>
    public long? Id { get; set; }

    /// <summary>组件名称</summary>
    public string? ComponentName { get; set; }

    /// <summary>方法名</summary>
    public string? MethodName { get; set; }

    /// <summary>参数</summary>
    public string? MethodParams { get; set; }

    /// <summary>预览spel值</summary>
    public string? ViewSpel { get; set; }

    /// <summary>状态（0正常 1停用）</summary>
    public string? Status { get; set; }

    /// <summary>备注</summary>
    public string? Remark { get; set; }
}
