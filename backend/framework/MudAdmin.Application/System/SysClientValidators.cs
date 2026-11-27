using FluentValidation;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Domain.System;

namespace MudAdmin.Application.System;

/// <summary>
/// 客户端入参校验（对应源 SysClientBo 的 AddGroup/EditGroup 约束）：
/// clientKey/clientSecret 非空、grantTypeList 非空；id 仅在修改时必填（源 EditGroup）。
/// </summary>
public sealed class SysClientBoValidator : AbstractValidator<SysClientBo>
{
    public SysClientBoValidator()
    {
        RuleFor(x => x.ClientKey).NotEmpty().WithMessage("客户端key不能为空");
        RuleFor(x => x.ClientSecret).NotEmpty().WithMessage("客户端秘钥不能为空");
        RuleFor(x => x.GrantTypeList)
            .Must(list => list is { Count: > 0 })
            .WithMessage("授权类型不能为空");
        RuleFor(x => x.Domain)
            .Must(domain => domain is null or "admin" or "biz")
            .WithMessage("客户端所属域非法");
        RuleFor(x => x.AccessPath)
            .MaximumLength(SysClient.MaxAccessPathLength)
            .WithMessage($"访问路径规则串不能超过 {SysClient.MaxAccessPathLength} 个字符");
    }
}

/// <summary>新增客户端命令校验</summary>
public sealed class AddSysClientCommandValidator : AbstractValidator<AddSysClientCommand>
{
    public AddSysClientCommandValidator() => RuleFor(x => x.Body).SetValidator(new SysClientBoValidator());
}

/// <summary>修改客户端命令校验（主键必填）</summary>
public sealed class UpdateSysClientCommandValidator : AbstractValidator<UpdateSysClientCommand>
{
    public UpdateSysClientCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new SysClientBoValidator());
        RuleFor(x => x.Body.Id).NotNull().WithMessage("id不能为空");
    }
}
