using FluentValidation;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Domain.System;

namespace MudAdmin.Application.System;

/// <summary>
/// 角色入参校验（对应源 SysRoleBo 的 jakarta.validation 约束）：
/// roleName/roleKey 非空且限长、roleSort 必填。
/// 源端 editPermission/changeStatus 无 @Validated，故不挂载本组规则。
/// </summary>
public sealed class SysRoleBoValidator : AbstractValidator<SysRoleBo>
{
    public SysRoleBoValidator()
    {
        RuleFor(x => x.RoleName)
            .NotEmpty().WithMessage("角色名称不能为空")
            .MaximumLength(SysRole.MaxRoleNameLength)
            .WithMessage($"角色名称长度不能超过{SysRole.MaxRoleNameLength}个字符");
        RuleFor(x => x.RoleKey)
            .NotEmpty().WithMessage("角色权限字符串不能为空")
            .MaximumLength(SysRole.MaxRoleKeyLength)
            .WithMessage($"权限字符长度不能超过{SysRole.MaxRoleKeyLength}个字符");
        RuleFor(x => x.RoleSort).NotNull().WithMessage("显示顺序不能为空");
    }
}

/// <summary>新增角色命令校验</summary>
public sealed class AddSysRoleCommandValidator : AbstractValidator<AddSysRoleCommand>
{
    public AddSysRoleCommandValidator() => RuleFor(x => x.Body).SetValidator(new SysRoleBoValidator());
}

/// <summary>修改角色基础信息命令校验（W8：编辑主链 version 必传，强 CAS 不做弱化通道）</summary>
public sealed class UpdateSysRoleCommandValidator : AbstractValidator<UpdateSysRoleCommand>
{
    public UpdateSysRoleCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new SysRoleBoValidator());
        RuleFor(x => x.Body.RoleId).NotNull().WithMessage("角色主键不能为空");
        RuleFor(x => x.Body.Version)
            .NotNull().WithMessage("数据版本不能为空，请刷新后重试")
            .GreaterThanOrEqualTo(1).WithMessage("数据版本非法，请刷新后重试");
    }
}

/// <summary>按域重建角色菜单授权命令校验（W8：version 必传；domain 必须是正式菜单域）</summary>
public sealed class UpdateSysRoleMenusCommandValidator : AbstractValidator<UpdateSysRoleMenusCommand>
{
    public UpdateSysRoleMenusCommandValidator()
    {
        RuleFor(x => x.Body.RoleId).NotNull().WithMessage("角色主键不能为空");
        RuleFor(x => x.Body.Domain)
            .Must(domain => domain is SysMenuDomains.Admin or SysMenuDomains.Biz)
            .WithMessage("菜单所属域非法");
        RuleFor(x => x.Body.Version)
            .NotNull().WithMessage("数据版本不能为空，请刷新后重试")
            .GreaterThanOrEqualTo(1).WithMessage("数据版本非法，请刷新后重试");
    }
}

/// <summary>修改角色数据权限命令校验（W8：version 必传，强 CAS 不做弱化通道）</summary>
public sealed class UpdateSysRoleDataScopeCommandValidator : AbstractValidator<UpdateSysRoleDataScopeCommand>
{
    public UpdateSysRoleDataScopeCommandValidator()
    {
        RuleFor(x => x.Body.RoleId).NotNull().WithMessage("角色主键不能为空");
        RuleFor(x => x.Body.Version)
            .NotNull().WithMessage("数据版本不能为空，请刷新后重试")
            .GreaterThanOrEqualTo(1).WithMessage("数据版本非法，请刷新后重试");
    }
}
