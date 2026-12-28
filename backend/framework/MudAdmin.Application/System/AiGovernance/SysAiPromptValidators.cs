using FluentValidation;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Domain.System;

namespace MudAdmin.Application.System;

public sealed class SysAiPromptBoValidator : AbstractValidator<SysAiPromptBo>
{
    public SysAiPromptBoValidator()
    {
        RuleFor(x => x.PromptKey)
            .NotEmpty().WithMessage("提示词标识不能为空")
            .Must(SysAiPrompt.IsValidKey).WithMessage("提示词标识格式不合法");
        RuleFor(x => x.Name).NotEmpty().WithMessage("提示词名称不能为空")
            .MaximumLength(SysAiPrompt.MaxNameLength).WithMessage("提示词名称过长");
        RuleFor(x => x.Content).NotEmpty().WithMessage("提示词正文不能为空")
            .MaximumLength(SysAiPrompt.MaxContentLength).WithMessage("提示词正文过长");
        RuleFor(x => x.Remark).MaximumLength(SysAiPrompt.MaxRemarkLength).WithMessage("备注过长");
    }
}

public sealed class AddSysAiPromptCommandValidator : AbstractValidator<AddSysAiPromptCommand>
{
    public AddSysAiPromptCommandValidator()
        => RuleFor(x => x.Body).SetValidator(new SysAiPromptBoValidator());
}

public sealed class UpdateSysAiPromptCommandValidator : AbstractValidator<UpdateSysAiPromptCommand>
{
    public UpdateSysAiPromptCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new SysAiPromptBoValidator());
        RuleFor(x => x.Body.Id).NotNull().WithMessage("提示词主键不能为空");
        RuleFor(x => x.Body.Version).NotNull().WithMessage("数据版本不能为空，请刷新后重试")
            .GreaterThanOrEqualTo(1).WithMessage("数据版本非法，请刷新后重试");
    }
}

public sealed class DeleteSysAiPromptCommandValidator : AbstractValidator<DeleteSysAiPromptCommand>
{
    public DeleteSysAiPromptCommandValidator()
    {
        RuleFor(x => x.Ids).NotEmpty().WithMessage("请至少选择一个提示词");
        RuleFor(x => x.Versions).NotEmpty().WithMessage("删除版本不能为空");
        RuleFor(x => x).Must(x => x.Ids.Length == x.Versions.Length)
            .WithMessage("提示词主键与版本数量不一致");
        RuleForEach(x => x.Versions).GreaterThanOrEqualTo(1).WithMessage("数据版本非法");
    }
}
