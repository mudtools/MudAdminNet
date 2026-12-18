using FluentValidation;

using MudAdmin.Api.Contracts.Dtos.System;

namespace MudAdmin.Application.System;

/// <summary>业务应用入参长度校验；编码不可修改等业务不变量由领域聚合保证。</summary>
public sealed class SysBusinessAppBoValidator : AbstractValidator<SysBusinessAppBo>
{
    public SysBusinessAppBoValidator()
    {
        RuleFor(x => x.Code)
            .MaximumLength(64).WithMessage("应用编码长度不能超过 64 个字符");
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("应用名称不能为空")
            .MaximumLength(50).WithMessage("应用名称长度不能超过 50 个字符");
        RuleFor(x => x.Description)
            .MaximumLength(500).WithMessage("应用描述长度不能超过 500 个字符");
    }
}
