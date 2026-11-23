using System.Globalization;

namespace MudAdmin.Modules.Workflow.Domain;

/// <summary>
/// 请假单（test_leave，示例业务表：演示业务单据与流程引擎联动的典型用法）。
/// 领域规则：请假天数 = 起止日期相差天数 + 1（截止日算一天）；申请编号取申请时刻毫秒值；
/// 表无 del_flag（源端物理删除），故继承 <see cref="AuditableEntity"/>。
/// </summary>
public class TestLeave : AuditableEntity, IAggregateRoot
{
    /// <summary>请假类型长度上限（对应表 varchar(255)）</summary>
    public const int MaxTextLength = 255;

    /// <summary>主键</summary>
    public long Id { get; set; }

    /// <summary>申请编号</summary>
    public string ApplyCode { get; set; } = string.Empty;

    /// <summary>请假类型（字典 leave_type）</summary>
    public string LeaveType { get; set; } = string.Empty;

    /// <summary>开始时间（日历日期：浮空语义，不做 UTC 换算）</summary>
    [CalendarDate]
    public DateTime? StartDate { get; set; }

    /// <summary>结束时间（日历日期：浮空语义，不做 UTC 换算）</summary>
    [CalendarDate]
    public DateTime? EndDate { get; set; }

    /// <summary>请假天数</summary>
    public int LeaveDays { get; set; }

    /// <summary>请假原因</summary>
    public string? Remark { get; set; }

    /// <summary>状态（draft/waiting/back/cancel/finish/termination/invalid）</summary>
    public string Status { get; set; } = WorkflowStatus.Draft;

    /// <summary>新增请假单（对应源 insertByBo：天数按起止日计算，状态缺省草稿）</summary>
    public static TestLeave Create(string? leaveType, DateTime? startDate, DateTime? endDate, string? remark,
        string? status, string? applyCode)
    {
        Validate(leaveType, startDate, endDate, remark);

        return new TestLeave
        {
            ApplyCode = string.IsNullOrWhiteSpace(applyCode) ? CurrentApplyCode() : applyCode!,
            LeaveType = leaveType!,
            StartDate = startDate,
            EndDate = endDate,
            LeaveDays = CalcLeaveDays(startDate, endDate),
            Remark = remark,
            Status = string.IsNullOrWhiteSpace(status) ? WorkflowStatus.Draft : status!
        };
    }

    /// <summary>修改请假单（对应源 updateByBo：起止日变化时重算天数）</summary>
    public void UpdateDetails(string? leaveType, DateTime? startDate, DateTime? endDate, string? remark,
        string? status)
    {
        Validate(leaveType, startDate, endDate, remark);

        LeaveType = leaveType!;
        StartDate = startDate;
        EndDate = endDate;
        LeaveDays = CalcLeaveDays(startDate, endDate);
        Remark = remark;
        if (!string.IsNullOrWhiteSpace(status))
        {
            Status = status!;
        }
    }

    /// <summary>申请编号（源 System.currentTimeMillis()，雪花 id 保证唯一，取时间戳毫秒）</summary>
    public static string CurrentApplyCode() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.CurrentCulture);

    /// <summary>请假天数 = 日期差 + 1（截止日算一天）</summary>
    public static int CalcLeaveDays(DateTime? startDate, DateTime? endDate)
    {
        if (startDate is not { } start || endDate is not { } end)
        {
            return 0;
        }
        var days = (end.Date - start.Date).Days;
        return days < 0 ? 0 : days + 1;
    }

    private static void Validate(string? leaveType, DateTime? startDate, DateTime? endDate, string? remark)
    {
        if (string.IsNullOrWhiteSpace(leaveType))
        {
            throw new DomainException("请假类型不能为空");
        }
        if (leaveType.Length > MaxTextLength || remark is { Length: > MaxTextLength })
        {
            throw new DomainException($"请假类型/原因长度不能超过 {MaxTextLength} 个字符");
        }
        if (startDate is null || endDate is null)
        {
            throw new DomainException("开始时间与结束时间不能为空");
        }
        if (endDate < startDate)
        {
            throw new DomainException("结束时间不能早于开始时间");
        }
    }
}
