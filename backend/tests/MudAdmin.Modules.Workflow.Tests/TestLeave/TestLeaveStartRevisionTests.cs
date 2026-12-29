using MudAdmin.Modules.Workflow.Application.Demo;
using MudAdmin.Modules.Workflow.Application;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Tests;

/// <summary>请假提交发起修订号校验：仅提交链路必填，新增与修改不承担发起并发约束。</summary>
public sealed class TestLeaveStartRevisionTests
{
    private static readonly DateTime StartDate = new(2026, 11, 18, 9, 0, 0, DateTimeKind.Unspecified);

    [Theory]
    [InlineData(null, "期望设计修订号不能为空")]
    [InlineData("", "期望设计修订号不能为空")]
    [InlineData(" ", "期望设计修订号不能为空")]
    [InlineData("abc", "期望设计修订号必须为非负整数")]
    [InlineData("-1", "期望设计修订号必须为非负整数")]
    [InlineData("1.5", "期望设计修订号必须为非负整数")]
    [InlineData("9223372036854775808", "期望设计修订号必须为非负整数")]
    public async Task 请假提交_修订号缺失或格式非法时被验证器拒绝(string? revision, string message)
    {
        var result = await new SubmitTestLeaveCommandValidator()
            .ValidateAsync(new SubmitTestLeaveCommand(Body(revision)));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == "Body.ExpectedRevision"
                                                && error.ErrorMessage == message);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("42")]
    [InlineData("9223372036854775807")]
    public async Task 请假提交_合法非负整数修订号通过验证(string revision)
    {
        var result = await new SubmitTestLeaveCommandValidator()
            .ValidateAsync(new SubmitTestLeaveCommand(Body(revision)));

        Assert.True(result.IsValid);
    }

    [Fact]
    public async Task 请假新增与修改_不要求提供发起修订号()
    {
        var body = Body(null);

        Assert.True((await new AddTestLeaveCommandValidator().ValidateAsync(new AddTestLeaveCommand(body))).IsValid);
        body.Id = 1;
        Assert.True((await new UpdateTestLeaveCommandValidator()
            .ValidateAsync(new UpdateTestLeaveCommand(body))).IsValid);
    }

    private static TestLeaveBo Body(string? expectedRevision) => new()
    {
        LeaveType = "事假",
        StartDate = StartDate,
        EndDate = StartDate.AddDays(1),
        ExpectedRevision = expectedRevision
    };
}
