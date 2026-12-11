using System.Globalization;

using FluentValidation;

using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>请假单入参校验（对应源 TestLeaveBo 的 @NotBlank/@NotNull 约束）</summary>
public sealed class TestLeaveBoValidator : AbstractValidator<TestLeaveBo>
{
    public TestLeaveBoValidator()
    {
        RuleFor(x => x.LeaveType)
            .NotEmpty().WithMessage("请假类型不能为空")
            .MaximumLength(TestLeave.MaxTextLength)
            .WithMessage($"请假类型长度不能超过 {TestLeave.MaxTextLength} 个字符");
        RuleFor(x => x.StartDate).NotNull().WithMessage("开始时间不能为空");
        RuleFor(x => x.EndDate).NotNull().WithMessage("结束时间不能为空");
        RuleFor(x => x.Remark)
            .MaximumLength(TestLeave.MaxTextLength)
            .WithMessage($"请假原因长度不能超过 {TestLeave.MaxTextLength} 个字符");
        RuleFor(x => x)
            .Must(x => x.StartDate is null || x.EndDate is null || x.EndDate >= x.StartDate)
            .WithMessage("结束时间不能早于开始时间");
    }
}

/// <summary>新增请假单命令校验</summary>
public sealed class AddTestLeaveCommandValidator : AbstractValidator<AddTestLeaveCommand>
{
    public AddTestLeaveCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new TestLeaveBoValidator());
    }
}

/// <summary>修改请假单命令校验（主键必填）</summary>
public sealed class UpdateTestLeaveCommandValidator : AbstractValidator<UpdateTestLeaveCommand>
{
    public UpdateTestLeaveCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new TestLeaveBoValidator());
        RuleFor(x => x.Body.Id).NotNull().WithMessage("主键不能为空");
    }
}

/// <summary>提交请假单命令校验</summary>
public sealed class SubmitTestLeaveCommandValidator : AbstractValidator<SubmitTestLeaveCommand>
{
    public SubmitTestLeaveCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new TestLeaveBoValidator());
        RuleFor(x => x.Body.ExpectedRevision)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("期望设计修订号不能为空")
            .Must(BeValidDesignRevision).WithMessage("期望设计修订号必须为非负整数");
    }

    private static bool BeValidDesignRevision(string? value)
        => long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var revision)
           && revision >= 0;
}
