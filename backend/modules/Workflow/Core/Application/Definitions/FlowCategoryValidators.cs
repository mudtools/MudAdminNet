using FluentValidation;

using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>流程分类入参校验（对应源 FlowCategoryBo 的 jakarta.validation 约束）</summary>
public sealed class FlowCategoryBoValidator : AbstractValidator<FlowCategoryBo>
{
    public FlowCategoryBoValidator()
    {
        RuleFor(x => x.CategoryName)
            .NotEmpty().WithMessage("流程分类名称不能为空")
            .MaximumLength(FlowCategory.MaxCategoryNameLength)
            .WithMessage($"流程分类名称长度不能超过 {FlowCategory.MaxCategoryNameLength} 个字符");
    }
}

/// <summary>新增流程分类命令校验（父分类必填）</summary>
public sealed class AddFlowCategoryCommandValidator : AbstractValidator<AddFlowCategoryCommand>
{
    public AddFlowCategoryCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new FlowCategoryBoValidator());
        RuleFor(x => x.Body.ParentId).NotNull().WithMessage("父级流程分类id不能为空");
    }
}

/// <summary>修改流程分类命令校验（主键与父分类必填）</summary>
public sealed class UpdateFlowCategoryCommandValidator : AbstractValidator<UpdateFlowCategoryCommand>
{
    public UpdateFlowCategoryCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new FlowCategoryBoValidator());
        RuleFor(x => x.Body.CategoryId).NotNull().WithMessage("流程分类ID不能为空");
        RuleFor(x => x.Body.ParentId).NotNull().WithMessage("父级流程分类id不能为空");
    }
}
