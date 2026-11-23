using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Excel;

namespace MudAdmin.Modules.Workflow.Dtos;

/// <summary>请假单视图（对应源 TestLeaveVo：含业务回填的流程编码 flowCode）</summary>
public class TestLeaveVo
{
    /// <summary>主键</summary>
    [ExcelColumn("id", Order = 1)]
    public long Id { get; set; }

    /// <summary>申请编号</summary>
    [ExcelColumn("申请编号", Order = 2)]
    public string? ApplyCode { get; set; }

    /// <summary>请假类型</summary>
    [ExcelColumn("请假类型", Order = 3, DictType = "leave_type")]
    public string? LeaveType { get; set; }

    /// <summary>开始时间（日历日期，DTO 投影需与实体同样标注）</summary>
    [CalendarDate]
    [ExcelColumn("开始时间", Order = 4, DateFormat = "yyyy-MM-dd HH:mm:ss")]
    public DateTime? StartDate { get; set; }

    /// <summary>结束时间（日历日期，DTO 投影需与实体同样标注）</summary>
    [CalendarDate]
    [ExcelColumn("结束时间", Order = 5, DateFormat = "yyyy-MM-dd HH:mm:ss")]
    public DateTime? EndDate { get; set; }

    /// <summary>请假天数</summary>
    [ExcelColumn("请假天数", Order = 6)]
    public int LeaveDays { get; set; }

    /// <summary>请假原因</summary>
    [ExcelColumn("请假原因", Order = 7)]
    public string? Remark { get; set; }

    /// <summary>状态（draft/waiting/back/cancel/finish/termination/invalid）</summary>
    [ExcelColumn("状态", Order = 8, DictType = "wf_business_status")]
    public string? Status { get; set; }

    /// <summary>流程编码（已发起时由流程实例反查返回，前端续提交使用）</summary>
    public string? FlowCode { get; set; }

    /// <summary>创建时间</summary>
    [ExcelColumn("创建时间", Order = 9, DateFormat = "yyyy-MM-dd HH:mm:ss")]
    public DateTime? CreateTime { get; set; }
}

/// <summary>请假单业务对象（对应源 TestLeaveBo：筛选条件 + 表单字段）</summary>
public class TestLeaveBo
{
    /// <summary>主键（编辑必填）</summary>
    public long? Id { get; set; }

    /// <summary>申请编号</summary>
    public string? ApplyCode { get; set; }

    /// <summary>请假类型</summary>
    public string? LeaveType { get; set; }

    /// <summary>开始时间</summary>
    public DateTime? StartDate { get; set; }

    /// <summary>结束时间</summary>
    public DateTime? EndDate { get; set; }

    /// <summary>请假天数（新增/修改时按起止日重算）</summary>
    public int? LeaveDays { get; set; }

    /// <summary>请假原因</summary>
    public string? Remark { get; set; }

    /// <summary>状态</summary>
    public string? Status { get; set; }

    /// <summary>流程编码（提交发起时使用；缺省取 SubmitTestLeaveCommandHandler.DefaultFlowCode = demo_leave）</summary>
    public string? FlowCode { get; set; }

    /// <summary>请假天数下限（筛选）</summary>
    public int? StartLeaveDays { get; set; }

    /// <summary>请假天数上限（筛选）</summary>
    public int? EndLeaveDays { get; set; }

    /// <summary>关键词（申请编号/请假类型/请假原因模糊匹配）</summary>
    public string? Keyword { get; set; }
}
