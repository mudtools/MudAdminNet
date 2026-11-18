using System.Text.Json;
using System.Text.RegularExpressions;

using FluentValidation;

using RuoYi.Api.Contracts.Dtos.System;
using RuoYi.Domain.System;

namespace RuoYi.Application.System;

/// <summary>
/// 菜单入参校验（对应源 SysMenuBo 的 jakarta.validation 约束）：
/// menuName/menuType 非空、orderNum 必填、path/component 限长、perms 格式（tool:build:list）、
/// activeMenu/ext 限长、queryParam 必须是 JSON 对象。
/// </summary>
public sealed partial class SysMenuBoValidator : AbstractValidator<SysMenuBo>
{
    /// <summary>权限标识格式（源 RegexConstants.PERMISSION_STRING）：空串或 a:b:c 三段</summary>
    [GeneratedRegex(@"^$|^[a-zA-Z0-9_]+:[a-zA-Z0-9_*]+:[a-zA-Z0-9_*]+$")]
    private static partial Regex PermissionRegex();

    public SysMenuBoValidator()
    {
        RuleFor(x => x.MenuName)
            .NotEmpty().WithMessage("菜单名称不能为空")
            .MaximumLength(SysMenu.MAX_MENU_NAME_LENGTH)
            .WithMessage($"菜单名称长度不能超过{SysMenu.MAX_MENU_NAME_LENGTH}个字符");

        RuleFor(x => x.MenuType).NotEmpty().WithMessage("菜单类型不能为空");
        RuleFor(x => x.OrderNum).NotNull().WithMessage("显示顺序不能为空");

        RuleFor(x => x.Path)
            .MaximumLength(SysMenu.MAX_PATH_LENGTH)
            .WithMessage($"路由地址长度不能超过{SysMenu.MAX_PATH_LENGTH}个字符");
        RuleFor(x => x.Component)
            .MaximumLength(SysMenu.MAX_COMPONENT_LENGTH)
            .WithMessage($"组件路径长度不能超过{SysMenu.MAX_COMPONENT_LENGTH}个字符");
        RuleFor(x => x.Perms)
            .MaximumLength(SysMenu.MAX_PERMS_LENGTH)
            .WithMessage($"权限标识长度不能超过{SysMenu.MAX_PERMS_LENGTH}个字符")
            .Must(perms => perms is null || PermissionRegex().IsMatch(perms))
            .WithMessage("权限标识必须符合 tool:build:list 格式");
        RuleFor(x => x.ActiveMenu)
            .MaximumLength(SysMenu.MAX_ACTIVE_MENU_LENGTH)
            .WithMessage($"激活菜单路径长度不能超过{SysMenu.MAX_ACTIVE_MENU_LENGTH}个字符");
        RuleFor(x => x.Ext)
            .MaximumLength(SysMenu.MAX_EXT_LENGTH)
            .WithMessage($"扩展字段长度不能超过{SysMenu.MAX_EXT_LENGTH}个字符");

        RuleFor(x => x.QueryParam)
            .Must(BeJsonObject)
            .When(x => !string.IsNullOrEmpty(x.QueryParam))
            .WithMessage("路由参数必须符合JSON格式");
    }

    /// <summary>路由参数必须是 JSON 对象（源 @JsonPattern(type = OBJECT)）</summary>
    private static bool BeJsonObject(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return true;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

/// <summary>新增菜单命令校验</summary>
public sealed class AddSysMenuCommandValidator : AbstractValidator<AddSysMenuCommand>
{
    public AddSysMenuCommandValidator() => RuleFor(x => x.Body).SetValidator(new SysMenuBoValidator());
}

/// <summary>修改菜单命令校验（主键必填）</summary>
public sealed class UpdateSysMenuCommandValidator : AbstractValidator<UpdateSysMenuCommand>
{
    public UpdateSysMenuCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new SysMenuBoValidator());
        RuleFor(x => x.Body.MenuId).NotNull().WithMessage("菜单主键不能为空");
    }
}
