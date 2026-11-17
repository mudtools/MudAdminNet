using FluentValidation;
using RuoYi.Api.Contracts.Dtos.System;
using RuoYi.Domain.System;

namespace RuoYi.Application.System;

/// <summary>
/// 参数配置入参校验（对应源 SysConfigBo 的 jakarta.validation 约束）：
/// 仅 add/edit 两个 Command 挂载（updateByKey 源端无 @Validated，不校验）。
/// 校验失败经 <see cref="Behaviors.ValidationBehavior{TRequest,TResponse}"/> 转 ServiceException
/// → R 错误体（code 500），与源 MethodArgumentNotValidException → R.fail(首条消息) 语义一致。
/// 长度上限与领域不变量（SysConfig.MAX_CONFIG_*_LENGTH）双保险。
/// </summary>
public sealed class SysConfigBoValidator : AbstractValidator<SysConfigBo>
{
    public SysConfigBoValidator()
    {
        RuleFor(x => x.ConfigName)
            .NotEmpty().WithMessage("参数名称不能为空")
            .MaximumLength(SysConfig.MAX_CONFIG_NAME_LENGTH).WithMessage($"参数名称不能超过{SysConfig.MAX_CONFIG_NAME_LENGTH}个字符");

        RuleFor(x => x.ConfigKey)
            .NotEmpty().WithMessage("参数键名不能为空")
            .MaximumLength(SysConfig.MAX_CONFIG_KEY_LENGTH).WithMessage($"参数键名长度不能超过{SysConfig.MAX_CONFIG_KEY_LENGTH}个字符");

        RuleFor(x => x.ConfigValue)
            .NotEmpty().WithMessage("参数键值不能为空")
            .MaximumLength(SysConfig.MAX_CONFIG_VALUE_LENGTH).WithMessage($"参数键值长度不能超过{SysConfig.MAX_CONFIG_VALUE_LENGTH}个字符");
    }
}

/// <summary>新增命令校验（复用 SysConfigBo 规则）</summary>
public sealed class AddSysConfigCommandValidator : AbstractValidator<AddSysConfigCommand>
{
    public AddSysConfigCommandValidator()
        => RuleFor(x => x.Body).SetValidator(new SysConfigBoValidator());
}

/// <summary>修改命令校验（复用 SysConfigBo 规则；主键必填）</summary>
public sealed class UpdateSysConfigCommandValidator : AbstractValidator<UpdateSysConfigCommand>
{
    public UpdateSysConfigCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new SysConfigBoValidator());
        RuleFor(x => x.Body.ConfigId).NotNull().WithMessage("参数主键不能为空");
    }
}