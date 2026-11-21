using System.Text.RegularExpressions;
using FluentValidation;
using RuoYi.Api.Contracts.Dtos.System;
using RuoYi.Domain.System;

namespace RuoYi.Application.System;

/// <summary>
/// 用户入参校验（对应源 SysUserBo 的 jakarta.validation 约束）：
/// userName 非空且 2–30、nickName 非空且 ≤30、email 格式与 ≤50、phoneNumber 手机号格式、roleIds 至少 1 个。
/// 源端另有 @Xss 注解（禁止脚本字符），由全局 XSS 中间件统一处理（随中间件管道迁移）。
/// </summary>
public sealed partial class SysUserBoValidator : AbstractValidator<SysUserBo>
{
    /// <summary>手机号格式（源 RegexConstants.MOBILE）</summary>
    [GeneratedRegex(@"^1[3-9]\d{9}$")]
    private static partial Regex MobileRegex();

    public SysUserBoValidator()
    {
        RuleFor(x => x.UserName)
            .NotEmpty().WithMessage("用户账号不能为空")
            .Length(SysUser.MIN_USER_NAME_LENGTH, SysUser.MAX_USER_NAME_LENGTH)
            .WithMessage($"用户账号长度必须在{SysUser.MIN_USER_NAME_LENGTH}到{SysUser.MAX_USER_NAME_LENGTH}个字符之间");

        RuleFor(x => x.NickName)
            .NotEmpty().WithMessage("用户昵称不能为空")
            .MaximumLength(SysUser.MAX_NICK_NAME_LENGTH)
            .WithMessage($"用户昵称长度不能超过{SysUser.MAX_NICK_NAME_LENGTH}个字符");

        RuleFor(x => x.Email)
            .EmailAddress().WithMessage("邮箱格式不正确")
            .MaximumLength(SysUser.MAX_EMAIL_LENGTH)
            .WithMessage($"邮箱长度不能超过{SysUser.MAX_EMAIL_LENGTH}个字符")
            .When(x => !string.IsNullOrEmpty(x.Email));

        RuleFor(x => x.PhoneNumber)
            .Must(phone => phone is null || MobileRegex().IsMatch(phone))
            .WithMessage("手机号格式不正确")
            .When(x => !string.IsNullOrEmpty(x.PhoneNumber));

        // 源 @Size(min=5, max=20) 对 null 不生效：新增用户可不填密码（回退 sys.user.initPassword），
        // 但提交了就必须满足长度；空串与越界均拒绝
        RuleFor(x => x.Password)
            .Length(5, 20)
            .WithMessage("密码长度必须在5到20个字符之间")
            .When(x => x.Password is not null);

        // 源 @Size(min = 1) 对 null 不生效：未提交角色表示"不改动关联"，提交空数组才算非法
        RuleFor(x => x.RoleIds)
            .Must(roles => roles is not { Length: 0 })
            .WithMessage("用户角色不能为空")
            .When(x => x.RoleIds is not null);
    }
}

/// <summary>新增用户命令校验</summary>
public sealed class AddSysUserCommandValidator : AbstractValidator<AddSysUserCommand>
{
    public AddSysUserCommandValidator() => RuleFor(x => x.Body).SetValidator(new SysUserBoValidator());
}

/// <summary>修改用户命令校验（主键必填；W8：编辑主链 version 必传，强 CAS 不做弱化通道）</summary>
public sealed class UpdateSysUserCommandValidator : AbstractValidator<UpdateSysUserCommand>
{
    public UpdateSysUserCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new SysUserBoValidator());
        RuleFor(x => x.Body.UserId).NotNull().WithMessage("用户主键不能为空");
        RuleFor(x => x.Body.Version)
            .NotNull().WithMessage("数据版本不能为空，请刷新后重试")
            .GreaterThanOrEqualTo(1).WithMessage("数据版本非法，请刷新后重试");
    }
}

/// <summary>
/// 重置密码命令校验（源 SysUserBo.password @Size(min=5, max=20)；重置无回退路径，必须显式提交）：
/// 非空 + 长度 5-20，杜绝空串变相锁号与弱口令。
/// </summary>
public sealed class ResetSysUserPwdCommandValidator : AbstractValidator<ResetSysUserPwdCommand>
{
    public ResetSysUserPwdCommandValidator()
    {
        RuleFor(x => x.Body.UserId).NotNull().WithMessage("用户主键不能为空");
        RuleFor(x => x.Body.Password)
            .NotEmpty().WithMessage("密码不能为空")
            .Length(5, 20).WithMessage("密码长度必须在5到20个字符之间");
    }
}

/// <summary>
/// 修改个人密码命令校验（源 SysUserPasswordBo：oldPassword/newPassword 均必填，newPassword @Size(min=5, max=20)）。
/// </summary>
public sealed class ChangeSysUserPwdCommandValidator : AbstractValidator<ChangeSysUserPwdCommand>
{
    public ChangeSysUserPwdCommandValidator()
    {
        RuleFor(x => x.OldPassword).NotEmpty().WithMessage("旧密码不能为空");
        RuleFor(x => x.NewPassword)
            .NotEmpty().WithMessage("新密码不能为空")
            .Length(5, 20).WithMessage("密码长度必须在5到20个字符之间");
    }
}
