using FluentValidation;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Domain.System;

namespace MudAdmin.Application.System;

/// <summary>
/// 业务敏感词规则入参校验：术语/别名非空与限长、别名必须含符号且不含空白、生效窗口顺序。
/// 唯一性与交叉冲突需要访问持久化，在命令 Handler 中校验。
/// </summary>
public sealed class SysSensitiveTermRuleBoValidator : AbstractValidator<SysSensitiveTermRuleBo>
{
    public SysSensitiveTermRuleBoValidator()
    {
        RuleFor(x => x.Term)
            .NotEmpty().WithMessage("敏感词不能为空")
            .MaximumLength(SysSensitiveTermRule.MaxTermLength)
            .WithMessage($"敏感词长度不能超过 {SysSensitiveTermRule.MaxTermLength} 个字符");
        RuleFor(x => x.Alias)
            .NotEmpty().WithMessage("别名不能为空")
            .MaximumLength(SysSensitiveTermRule.MaxAliasLength)
            .WithMessage($"别名长度不能超过 {SysSensitiveTermRule.MaxAliasLength} 个字符")
            .Must(static alias => alias is null || !alias.Any(char.IsWhiteSpace))
            .WithMessage("别名不能包含空白字符")
            .Must(static alias => alias is null || MinLengthAfterTrim(alias) && SysSensitiveTermRule.HasAliasMarker(alias.Trim()))
            .WithMessage("别名必须包含至少一个符号（如 #）以区别于普通文本");
        RuleFor(x => x)
            .Must(static x => !x.EffectiveFrom.HasValue || !x.EffectiveTo.HasValue || x.EffectiveFrom < x.EffectiveTo)
            .WithMessage("生效终点必须晚于生效起点");
    }

    private static bool MinLengthAfterTrim(string value) => value.Trim().Length > 0;
}

/// <summary>新增规则命令校验</summary>
public sealed class AddSysSensitiveTermRuleCommandValidator : AbstractValidator<AddSysSensitiveTermRuleCommand>
{
    public AddSysSensitiveTermRuleCommandValidator()
        => RuleFor(x => x.Body).SetValidator(new SysSensitiveTermRuleBoValidator());
}

/// <summary>修改规则命令校验（主键与版本必填）</summary>
public sealed class UpdateSysSensitiveTermRuleCommandValidator : AbstractValidator<UpdateSysSensitiveTermRuleCommand>
{
    public UpdateSysSensitiveTermRuleCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new SysSensitiveTermRuleBoValidator());
        RuleFor(x => x.Body.RuleId).NotNull().WithMessage("规则主键不能为空");
        RuleFor(x => x.Body.Version)
            .NotNull().WithMessage("数据版本不能为空，请刷新后重试")
            .GreaterThanOrEqualTo(1).WithMessage("数据版本非法，请刷新后重试");
    }
}

/// <summary>预览入参校验（仅限制长度）</summary>
public sealed class SysSensitiveTermPreviewBoValidator : AbstractValidator<SysSensitiveTermPreviewBo>
{
    public SysSensitiveTermPreviewBoValidator()
        => RuleFor(x => x.Text).MaximumLength(2000).WithMessage("预览文本不能超过 2000 个字符");
}
