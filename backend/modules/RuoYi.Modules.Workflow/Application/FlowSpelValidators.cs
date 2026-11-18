using FluentValidation;

using RuoYi.Modules.Workflow.Domain;
using RuoYi.Modules.Workflow.Dtos;

namespace RuoYi.Modules.Workflow.Application;

/// <summary>流程 SpEL 表达式入参校验（对应源 FlowSpelBo 的 @NotBlank 约束）</summary>
public sealed class FlowSpelBoValidator : AbstractValidator<FlowSpelBo>
{
    public FlowSpelBoValidator()
    {
        RuleFor(x => x.ViewSpel)
            .NotEmpty().WithMessage("预览spel值不能为空")
            .MaximumLength(FlowSpel.MAX_TEXT_LENGTH)
            .WithMessage($"预览spel值长度不能超过 {FlowSpel.MAX_TEXT_LENGTH} 个字符");
        RuleFor(x => x.Status)
            .NotEmpty().WithMessage("状态（0正常 1停用）不能为空")
            .MaximumLength(1).WithMessage("状态长度不能超过 1 个字符");
        RuleFor(x => x.ComponentName)
            .MaximumLength(FlowSpel.MAX_TEXT_LENGTH)
            .WithMessage($"组件名称长度不能超过 {FlowSpel.MAX_TEXT_LENGTH} 个字符");
        RuleFor(x => x.MethodName)
            .MaximumLength(FlowSpel.MAX_TEXT_LENGTH)
            .WithMessage($"方法名长度不能超过 {FlowSpel.MAX_TEXT_LENGTH} 个字符");
        RuleFor(x => x.MethodParams)
            .MaximumLength(FlowSpel.MAX_TEXT_LENGTH)
            .WithMessage($"参数长度不能超过 {FlowSpel.MAX_TEXT_LENGTH} 个字符");
        RuleFor(x => x.Remark)
            .MaximumLength(FlowSpel.MAX_TEXT_LENGTH)
            .WithMessage($"备注长度不能超过 {FlowSpel.MAX_TEXT_LENGTH} 个字符");
    }
}

/// <summary>新增流程 SpEL 表达式命令校验</summary>
public sealed class AddFlowSpelCommandValidator : AbstractValidator<AddFlowSpelCommand>
{
    public AddFlowSpelCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new FlowSpelBoValidator());
    }
}

/// <summary>修改流程 SpEL 表达式命令校验（主键必填）</summary>
public sealed class UpdateFlowSpelCommandValidator : AbstractValidator<UpdateFlowSpelCommand>
{
    public UpdateFlowSpelCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new FlowSpelBoValidator());
        RuleFor(x => x.Body.Id).NotNull().WithMessage("主键不能为空");
    }
}
