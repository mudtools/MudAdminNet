using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>请假单领域规则（对应源 TestLeaveServiceImpl.insertByBo / updateByBo 的天数计算与状态缺省）</summary>
public class TestLeaveTests
{
    private static readonly DateTime Start = new(2026, 11, 18, 9, 0, 0, DateTimeKind.Unspecified);

    [Fact]
    public void 新增_天数应为日期差加一()
    {
        var leave = TestLeave.Create("事假", Start, Start.AddDays(2), "事假两天", null, null);

        Assert.Equal(3, leave.LeaveDays);
        Assert.Equal(WorkflowStatus.Draft, leave.Status);
        Assert.False(string.IsNullOrWhiteSpace(leave.ApplyCode));
    }

    [Fact]
    public void 新增_同日请假为一天()
        => Assert.Equal(1, TestLeave.CalcLeaveDays(Start, Start));

    [Fact]
    public void 新增_类型必填()
        => Assert.Throws<DomainException>(() => TestLeave.Create(" ", Start, Start.AddDays(1), null, null, null));

    [Fact]
    public void 新增_结束早于开始应拒绝()
        => Assert.Throws<DomainException>(() =>
            TestLeave.Create("事假", Start, Start.AddDays(-1), null, null, null));

    [Fact]
    public void 新增_保留自定义申请编号()
    {
        var leave = TestLeave.Create("事假", Start, Start.AddDays(1), null, "waiting", "A20261118");

        Assert.Equal("A20261118", leave.ApplyCode);
        Assert.Equal("waiting", leave.Status);
    }

    [Fact]
    public void 修改_起止日变化应重算天数()
    {
        var leave = TestLeave.Create("事假", Start, Start.AddDays(1), null, null, null);

        leave.UpdateDetails("年假", Start, Start.AddDays(4), "年假五天", null);

        Assert.Equal(5, leave.LeaveDays);
        Assert.Equal("年假", leave.LeaveType);
        Assert.Equal(WorkflowStatus.Draft, leave.Status);
    }

    [Fact]
    public void 修改_传入状态应覆盖()
    {
        var leave = TestLeave.Create("事假", Start, Start.AddDays(1), null, null, null);

        leave.UpdateDetails("事假", Start, Start.AddDays(1), null, "back");

        Assert.Equal("back", leave.Status);
    }
}
