using System.Text.Json;

using FluentValidation;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Application.System;

/// <summary>
/// 菜单入参校验（对应源 SysMenuBo 的 jakarta.validation 约束）：
/// menuName/menuType 非空、orderNum 必填、path/component 限长、perms 格式（tool:build:list）、
/// activeMenu/ext 限长、queryParam 必须是 JSON 对象。
/// </summary>
public sealed partial class SysMenuBoValidator : AbstractValidator<SysMenuBo>
{
    public SysMenuBoValidator()
    {
        RuleFor(x => x.MenuName)
            .NotEmpty().WithMessage("菜单名称不能为空")
            .MaximumLength(SysMenu.MaxMenuNameLength)
            .WithMessage($"菜单名称长度不能超过{SysMenu.MaxMenuNameLength}个字符");

        RuleFor(x => x.I18nKey)
            .MaximumLength(SysMenu.MaxI18nKeyLength)
            .WithMessage($"国际化键长度不能超过{SysMenu.MaxI18nKeyLength}个字符");

        RuleFor(x => x.MenuType).NotEmpty().WithMessage("菜单类型不能为空");
        RuleFor(x => x.OrderNum).NotNull().WithMessage("显示顺序不能为空");

        RuleFor(x => x.Path)
            .MaximumLength(SysMenu.MaxPathLength)
            .WithMessage($"路由地址长度不能超过{SysMenu.MaxPathLength}个字符");
        RuleFor(x => x.Component)
            .MaximumLength(SysMenu.MaxComponentLength)
            .WithMessage($"组件路径长度不能超过{SysMenu.MaxComponentLength}个字符");
        RuleFor(x => x.Perms)
            .MaximumLength(SysMenu.MaxPermsLength)
            .WithMessage($"权限标识长度不能超过{SysMenu.MaxPermsLength}个字符")
            .Must(perms => perms is null || ValidationPatterns.PermissionCode().IsMatch(perms))
            .WithMessage("权限标识必须符合 tool:build:list 格式");
        RuleFor(x => x.ActiveMenu)
            .MaximumLength(SysMenu.MaxActiveMenuLength)
            .WithMessage($"激活菜单路径长度不能超过{SysMenu.MaxActiveMenuLength}个字符");
        RuleFor(x => x.Ext)
            .MaximumLength(SysMenu.MaxExtLength)
            .WithMessage($"扩展字段长度不能超过{SysMenu.MaxExtLength}个字符");

        RuleFor(x => x.QueryParam)
            .Must(BeJsonObject)
            .When(x => !string.IsNullOrEmpty(x.QueryParam))
            .WithMessage("路由参数必须符合JSON格式");

        RuleFor(x => x.Domain)
            .Must(domain => domain is null or SysMenuDomains.Admin or SysMenuDomains.Biz)
            .WithMessage("菜单所属域非法");
        RuleFor(x => x.BusinessAppId)
            .Must(id => id is null or > 0)
            .WithMessage("业务应用ID非法");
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
