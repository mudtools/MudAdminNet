using FluentValidation;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Domain.System;

namespace MudAdmin.Application.System;

/// <summary>单据规则表单校验（字段级约束；模板不变量由领域 <c>BillCodeTemplate</c> 双保险）。</summary>
public sealed class SysBillRuleBoValidator : AbstractValidator<SysBillRuleBo>
{
    public SysBillRuleBoValidator()
    {
        RuleFor(x => x.RuleName)
            .NotEmpty().WithMessage("规则名称不能为空")
            .MaximumLength(SysBillRule.MaxRuleNameLength)
            .WithMessage($"规则名称不能超过 {SysBillRule.MaxRuleNameLength} 个字符");
        RuleFor(x => x.Category)
            .MaximumLength(SysBillRule.MaxCategoryLength)
            .WithMessage($"分类不能超过 {SysBillRule.MaxCategoryLength} 个字符");
        RuleFor(x => x.Segments)
            .NotNull().WithMessage("编号模板不能为空")
            .Must(segments => segments is { Count: > 0 }).WithMessage("编号模板不能为空");
        RuleFor(x => x.UniqueFlag)
            .Must(flag => flag is null or "Y" or "N").WithMessage("唯一标志只能是 Y/N");
        RuleFor(x => x.TimeZone)
            .MaximumLength(SysBillRule.MaxTimeZoneLength)
            .WithMessage($"时区标识不能超过 {SysBillRule.MaxTimeZoneLength} 个字符");
        RuleFor(x => x.Status)
            .Must(status => status is null or "0" or "1").WithMessage("规则状态只能是 0（正常）或 1（停用）");
        RuleFor(x => x.Sort)
            .GreaterThanOrEqualTo(0).WithMessage("排序不能为负数")
            .When(x => x.Sort.HasValue);
        RuleFor(x => x.Remark)
            .MaximumLength(SysBillRule.MaxRemarkLength)
            .WithMessage($"备注不能超过 {SysBillRule.MaxRemarkLength} 个字符");
    }
}

/// <summary>新增规则命令校验（编码格式与领域一致）</summary>
public sealed class AddSysBillRuleCommandValidator : AbstractValidator<AddSysBillRuleCommand>
{
    public AddSysBillRuleCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new SysBillRuleBoValidator());
        RuleFor(x => x.Body.RuleCode)
            .NotEmpty().WithMessage("规则编码不能为空")
            .Matches("^[A-Za-z][A-Za-z0-9_]{2,63}$")
            .WithMessage("规则编码必须以字母开头，仅允许字母/数字/下划线，长度 3–64");
    }
}

/// <summary>修改规则命令校验（编码可回传但不可改；编辑主链 version 必传）</summary>
public sealed class UpdateSysBillRuleCommandValidator : AbstractValidator<UpdateSysBillRuleCommand>
{
    public UpdateSysBillRuleCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new SysBillRuleBoValidator());
        RuleFor(x => x.Body.Id).NotNull().WithMessage("规则主键不能为空");
        RuleFor(x => x.Body.Version)
            .NotNull().WithMessage("数据版本不能为空，请刷新后重试")
            .GreaterThanOrEqualTo(1).WithMessage("数据版本非法，请刷新后重试");
    }
}

/// <summary>启停命令校验</summary>
public sealed class ChangeSysBillRuleStatusCommandValidator : AbstractValidator<ChangeSysBillRuleStatusCommand>
{
    public ChangeSysBillRuleStatusCommandValidator()
    {
        RuleFor(x => x.Id).GreaterThan(0).WithMessage("规则主键不能为空");
        RuleFor(x => x.Status).Must(status => status is "0" or "1")
            .WithMessage("规则状态只能是 0（正常）或 1（停用）");
        RuleFor(x => x.Version)
            .NotNull().WithMessage("数据版本不能为空，请刷新后重试")
            .GreaterThanOrEqualTo(1).WithMessage("数据版本非法，请刷新后重试");
    }
}

/// <summary>删除命令校验</summary>
public sealed class DeleteSysBillRuleCommandValidator : AbstractValidator<DeleteSysBillRuleCommand>
{
    public DeleteSysBillRuleCommandValidator()
    {
        RuleFor(x => x.Ids).NotEmpty().WithMessage("请选择要删除的单据规则");
    }
}

/// <summary>重置流水命令校验（原因必填，落操作日志）</summary>
public sealed class ResetSysBillRuleSequenceCommandValidator : AbstractValidator<ResetSysBillRuleSequenceCommand>
{
    public ResetSysBillRuleSequenceCommandValidator()
    {
        RuleFor(x => x.Body.Id).NotNull().WithMessage("规则主键不能为空");
        RuleFor(x => x.Body.Reason)
            .NotEmpty().WithMessage("重置原因不能为空")
            .MaximumLength(500).WithMessage("重置原因不能超过 500 个字符");
    }
}

/// <summary>试算命令校验</summary>
public sealed class PreviewBillCodeCommandValidator : AbstractValidator<PreviewBillCodeCommand>
{
    public PreviewBillCodeCommandValidator()
    {
        RuleFor(x => x.Body.RuleCode).NotEmpty().WithMessage("规则编码不能为空");
    }
}
