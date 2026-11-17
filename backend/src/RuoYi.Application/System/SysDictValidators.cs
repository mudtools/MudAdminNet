using FluentValidation;
using RuoYi.Api.Contracts.Dtos.System;
using RuoYi.Domain.System;

namespace RuoYi.Application.System;

/// <summary>
/// 字典类型入参校验（对应源 SysDictTypeBo 的 jakarta.validation 约束）：
/// 名称/类型非空 + 长度上限 + 字典类型格式（字母开头，小写字母/数字/下划线）。
/// 校验失败经 <see cref="Behaviors.ValidationBehavior{TRequest,TResponse}"/> 转 ServiceException
/// → R 错误体（code 500），与源 MethodArgumentNotValidException → R.fail(首条消息) 语义一致。
/// 长度上限与领域不变量（SysDictType.MAX_DICT_*_LENGTH）双保险。
/// </summary>
public sealed class SysDictTypeBoValidator : AbstractValidator<SysDictTypeBo>
{
    public SysDictTypeBoValidator()
    {
        RuleFor(x => x.DictName)
            .NotEmpty().WithMessage("字典名称不能为空")
            .MaximumLength(SysDictType.MAX_DICT_NAME_LENGTH).WithMessage($"字典类型名称长度不能超过{SysDictType.MAX_DICT_NAME_LENGTH}个字符");

        RuleFor(x => x.DictType)
            .NotEmpty().WithMessage("字典类型不能为空")
            .MaximumLength(SysDictType.MAX_DICT_TYPE_LENGTH).WithMessage($"字典类型类型长度不能超过{SysDictType.MAX_DICT_TYPE_LENGTH}个字符")
            .Matches("^[a-z][a-z0-9_]*$").WithMessage("字典类型必须以字母开头，且只能为（小写字母，数字，下滑线）");
    }
}

/// <summary>新增字典类型命令校验（复用 SysDictTypeBo 规则）</summary>
public sealed class AddSysDictTypeCommandValidator : AbstractValidator<AddSysDictTypeCommand>
{
    public AddSysDictTypeCommandValidator()
        => RuleFor(x => x.Body).SetValidator(new SysDictTypeBoValidator());
}

/// <summary>修改字典类型命令校验（复用 SysDictTypeBo 规则；主键必填）</summary>
public sealed class UpdateSysDictTypeCommandValidator : AbstractValidator<UpdateSysDictTypeCommand>
{
    public UpdateSysDictTypeCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new SysDictTypeBoValidator());
        RuleFor(x => x.Body.DictId).NotNull().WithMessage("字典类型主键不能为空");
    }
}

/// <summary>
/// 字典数据入参校验（对应源 SysDictDataBo 的 jakarta.validation 约束）：
/// 标签/键值/类型非空 + 长度上限；样式属性长度上限。
/// </summary>
public sealed class SysDictDataBoValidator : AbstractValidator<SysDictDataBo>
{
    public SysDictDataBoValidator()
    {
        RuleFor(x => x.DictLabel)
            .NotEmpty().WithMessage("字典标签不能为空")
            .MaximumLength(SysDictData.MAX_DICT_LABEL_LENGTH).WithMessage($"字典标签长度不能超过{SysDictData.MAX_DICT_LABEL_LENGTH}个字符");

        RuleFor(x => x.DictValue)
            .NotEmpty().WithMessage("字典键值不能为空")
            .MaximumLength(SysDictData.MAX_DICT_VALUE_LENGTH).WithMessage($"字典键值长度不能超过{SysDictData.MAX_DICT_VALUE_LENGTH}个字符");

        RuleFor(x => x.DictType)
            .NotEmpty().WithMessage("字典类型不能为空")
            .MaximumLength(SysDictData.MAX_DICT_TYPE_LENGTH).WithMessage($"字典类型长度不能超过{SysDictData.MAX_DICT_TYPE_LENGTH}个字符");

        RuleFor(x => x.CssClass)
            .MaximumLength(SysDictData.MAX_CSS_CLASS_LENGTH).WithMessage($"样式属性长度不能超过{SysDictData.MAX_CSS_CLASS_LENGTH}个字符");
    }
}

/// <summary>新增字典数据命令校验（复用 SysDictDataBo 规则）</summary>
public sealed class AddSysDictDataCommandValidator : AbstractValidator<AddSysDictDataCommand>
{
    public AddSysDictDataCommandValidator()
        => RuleFor(x => x.Body).SetValidator(new SysDictDataBoValidator());
}

/// <summary>修改字典数据命令校验（复用 SysDictDataBo 规则；主键必填）</summary>
public sealed class UpdateSysDictDataCommandValidator : AbstractValidator<UpdateSysDictDataCommand>
{
    public UpdateSysDictDataCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new SysDictDataBoValidator());
        RuleFor(x => x.Body.DictCode).NotNull().WithMessage("字典数据主键不能为空");
    }
}