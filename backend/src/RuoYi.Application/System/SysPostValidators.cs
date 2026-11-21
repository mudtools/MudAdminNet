using FluentValidation;
using RuoYi.Api.Contracts.Dtos.System;
using RuoYi.Domain.System;

namespace RuoYi.Application.System;

/// <summary>
/// 岗位入参校验（对应源 SysPostBo 的 jakarta.validation 约束）：
/// deptId/postSort 必填、postCode/postName 非空且限长、postCategory 限长。
/// 校验失败经 <see cref="Behaviors.ValidationBehavior{TRequest,TResponse}"/> 转 ServiceException → R 错误体，
/// 与源 MethodArgumentNotValidException → R.fail(首条消息) 语义一致；领域不变量为双保险。
/// </summary>
public sealed class SysPostBoValidator : AbstractValidator<SysPostBo>
{
    public SysPostBoValidator()
    {
        RuleFor(x => x.DeptId).NotNull().WithMessage("部门id不能为空");
        RuleFor(x => x.PostCode)
            .NotEmpty().WithMessage("岗位编码不能为空")
            .MaximumLength(SysPost.MAX_POST_CODE_LENGTH)
            .WithMessage($"岗位编码长度不能超过{SysPost.MAX_POST_CODE_LENGTH}个字符");
        RuleFor(x => x.PostName)
            .NotEmpty().WithMessage("岗位名称不能为空")
            .MaximumLength(SysPost.MAX_POST_NAME_LENGTH)
            .WithMessage($"岗位名称长度不能超过{SysPost.MAX_POST_NAME_LENGTH}个字符");
        RuleFor(x => x.PostCategory)
            .MaximumLength(SysPost.MAX_POST_CATEGORY_LENGTH)
            .WithMessage($"类别编码长度不能超过{SysPost.MAX_POST_CATEGORY_LENGTH}个字符");
        RuleFor(x => x.PostSort).NotNull().WithMessage("显示顺序不能为空");
    }
}

/// <summary>新增岗位命令校验（源 @Validated @RequestBody）</summary>
public sealed class AddSysPostCommandValidator : AbstractValidator<AddSysPostCommand>
{
    public AddSysPostCommandValidator() => RuleFor(x => x.Body).SetValidator(new SysPostBoValidator());
}

/// <summary>修改岗位命令校验（源 @Validated @RequestBody；主键必填；W8：编辑主链 version 必传）</summary>
public sealed class UpdateSysPostCommandValidator : AbstractValidator<UpdateSysPostCommand>
{
    public UpdateSysPostCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new SysPostBoValidator());
        RuleFor(x => x.Body.PostId).NotNull().WithMessage("岗位主键不能为空");
        RuleFor(x => x.Body.Version)
            .NotNull().WithMessage("数据版本不能为空，请刷新后重试")
            .GreaterThanOrEqualTo(1).WithMessage("数据版本非法，请刷新后重试");
    }
}
