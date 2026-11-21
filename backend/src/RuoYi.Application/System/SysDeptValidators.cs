using FluentValidation;

using RuoYi.Api.Contracts.Dtos.System;
using RuoYi.Domain.System;

namespace RuoYi.Application.System;

/// <summary>
/// 部门入参校验（对应源 SysDeptBo 的 jakarta.validation 约束）：
/// deptName 非空且 ≤30、deptCategory ≤100、orderNum 必填、phone ≤11、email 格式与 ≤50。
/// </summary>
public sealed class SysDeptBoValidator : AbstractValidator<SysDeptBo>
{
    public SysDeptBoValidator()
    {
        RuleFor(x => x.DeptName)
            .NotEmpty().WithMessage("部门名称不能为空")
            .MaximumLength(SysDept.MAX_DEPT_NAME_LENGTH)
            .WithMessage($"部门名称长度不能超过{SysDept.MAX_DEPT_NAME_LENGTH}个字符");
        RuleFor(x => x.DeptCategory)
            .MaximumLength(SysDept.MAX_DEPT_CATEGORY_LENGTH)
            .WithMessage($"部门类别编码长度不能超过{SysDept.MAX_DEPT_CATEGORY_LENGTH}个字符");
        RuleFor(x => x.OrderNum).NotNull().WithMessage("显示顺序不能为空");
        RuleFor(x => x.Phone)
            .MaximumLength(SysDept.MAX_PHONE_LENGTH)
            .WithMessage($"联系电话长度不能超过{SysDept.MAX_PHONE_LENGTH}个字符");
        RuleFor(x => x.Email)
            .EmailAddress().WithMessage("邮箱格式不正确")
            .MaximumLength(SysDept.MAX_EMAIL_LENGTH)
            .WithMessage($"邮箱长度不能超过{SysDept.MAX_EMAIL_LENGTH}个字符");
    }
}

/// <summary>新增部门命令校验（父部门必填）</summary>
public sealed class AddSysDeptCommandValidator : AbstractValidator<AddSysDeptCommand>
{
    public AddSysDeptCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new SysDeptBoValidator());
        RuleFor(x => x.Body.ParentId).NotNull().WithMessage("父部门ID不能为空");
    }
}

/// <summary>修改部门命令校验（主键必填；W8：编辑主链 version 必传，强 CAS 不做弱化通道）</summary>
public sealed class UpdateSysDeptCommandValidator : AbstractValidator<UpdateSysDeptCommand>
{
    public UpdateSysDeptCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new SysDeptBoValidator());
        RuleFor(x => x.Body.DeptId).NotNull().WithMessage("部门主键不能为空");
        RuleFor(x => x.Body.Version)
            .NotNull().WithMessage("数据版本不能为空，请刷新后重试")
            .GreaterThanOrEqualTo(1).WithMessage("数据版本非法，请刷新后重试");
    }
}
