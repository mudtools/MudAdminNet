using FluentValidation;
using RuoYi.Api.Contracts.Dtos.System;
using RuoYi.Domain.System;

namespace RuoYi.Application.System;

/// <summary>
/// 公告入参校验（对应源 SysNoticeBo 的 jakarta.validation 约束）：
/// noticeTitle 非空且 ≤50（源端另含 @Xss，由全局 XSS 中间件统一处理）。
/// </summary>
public sealed class SysNoticeBoValidator : AbstractValidator<SysNoticeBo>
{
    public SysNoticeBoValidator()
    {
        RuleFor(x => x.NoticeTitle)
            .NotEmpty().WithMessage("公告标题不能为空")
            .MaximumLength(SysNotice.MAX_NOTICE_TITLE_LENGTH)
            .WithMessage($"公告标题不能超过{SysNotice.MAX_NOTICE_TITLE_LENGTH}个字符");
    }
}

/// <summary>新增公告命令校验</summary>
public sealed class AddSysNoticeCommandValidator : AbstractValidator<AddSysNoticeCommand>
{
    public AddSysNoticeCommandValidator() => RuleFor(x => x.Body).SetValidator(new SysNoticeBoValidator());
}

/// <summary>修改公告命令校验</summary>
public sealed class UpdateSysNoticeCommandValidator : AbstractValidator<UpdateSysNoticeCommand>
{
    public UpdateSysNoticeCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new SysNoticeBoValidator());
        RuleFor(x => x.Body.NoticeId).NotNull().WithMessage("公告主键不能为空");
    }
}
