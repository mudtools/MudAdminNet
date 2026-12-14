using FluentValidation;

using MudAdmin.Modules.OrgSync.Application;
using MudAdmin.Modules.OrgSync.Domain;
using MudAdmin.Modules.OrgSync.Dtos;

namespace MudAdmin.Modules.OrgSync.Application.Validators;

/// <summary>新增同步源校验：标识格式/长度/必填项前置拦截，避免脏数据落库。</summary>
public sealed class CreateOrgSyncSourceCommandValidator : AbstractValidator<CreateOrgSyncSourceCommand>
{
    public CreateOrgSyncSourceCommandValidator()
    {
        RuleFor(x => x.Body).NotNull().WithMessage("同步源参数不能为空");
        RuleFor(x => x.Body!.Source)
            .NotEmpty().WithMessage("带源标识不能为空")
            .MaximumLength(OrgSyncSource.MaxSourceLength)
            .Matches("^[a-z0-9:_]+$").WithMessage("带源标识只能包含小写字母、数字、冒号与下划线");
        RuleFor(x => x.Body.KeyName)
            .NotEmpty().WithMessage("配置项后缀名不能为空")
            .MaximumLength(OrgSyncSource.MaxKeyNameLength);
        RuleFor(x => x.Body.DisplayName)
            .NotEmpty().WithMessage("显示名称不能为空")
            .MaximumLength(OrgSyncSource.MaxDisplayNameLength);
        RuleFor(x => x.Body.AppId)
            .NotEmpty().WithMessage("应用 appId 不能为空")
            .MaximumLength(OrgSyncSource.MaxCredentialPlainTextLength);
        RuleFor(x => x.Body.AppSecret)
            .NotEmpty().WithMessage("应用 appSecret 不能为空")
            .MaximumLength(OrgSyncSource.MaxCredentialPlainTextLength);
        RuleFor(x => x.Body.ScopeConfig)
            .MaximumLength(OrgSyncSource.MaxScopeConfigLength).When(x => x.Body.ScopeConfig is not null);
    }
}

/// <summary>修改同步源校验：凭据仅在显式提供时校验长度。</summary>
public sealed class UpdateOrgSyncSourceCommandValidator : AbstractValidator<UpdateOrgSyncSourceCommand>
{
    public UpdateOrgSyncSourceCommandValidator()
    {
        RuleFor(x => x.Body).NotNull().WithMessage("同步源参数不能为空");
        RuleFor(x => x.Body!.Id).GreaterThan(0).WithMessage("同步源主键不能为空");
        RuleFor(x => x.Body.KeyName)
            .NotEmpty().WithMessage("配置项后缀名不能为空")
            .MaximumLength(OrgSyncSource.MaxKeyNameLength);
        RuleFor(x => x.Body.DisplayName)
            .NotEmpty().WithMessage("显示名称不能为空")
            .MaximumLength(OrgSyncSource.MaxDisplayNameLength);
        RuleFor(x => x.Body.AppId).MaximumLength(OrgSyncSource.MaxCredentialPlainTextLength)
            .When(x => !string.IsNullOrWhiteSpace(x.Body.AppId));
        RuleFor(x => x.Body.AppSecret).MaximumLength(OrgSyncSource.MaxCredentialPlainTextLength)
            .When(x => !string.IsNullOrWhiteSpace(x.Body.AppSecret));
    }
}

/// <summary>范围配置更新校验。</summary>
public sealed class UpdateOrgSyncSourceScopesCommandValidator : AbstractValidator<UpdateOrgSyncSourceScopesCommand>
{
    public UpdateOrgSyncSourceScopesCommandValidator()
    {
        RuleFor(x => x.SourceId).GreaterThan(0);
        RuleFor(x => x.ScopeConfig).MaximumLength(OrgSyncSource.MaxScopeConfigLength)
            .When(x => x.ScopeConfig is not null);
    }
}

/// <summary>触发参数校验。</summary>
public sealed class TriggerOrgSyncRunCommandValidator : AbstractValidator<TriggerOrgSyncRunCommand>
{
    public TriggerOrgSyncRunCommandValidator()
    {
        RuleFor(x => x.SourceId).GreaterThan(0).WithMessage("同步源主键不能为空");
        RuleFor(x => x.TriggerType)
            .Must(type => string.IsNullOrEmpty(type) || type.Length <= OrgSyncRun.MaxTriggerTypeLength)
            .WithMessage($"触发类型不超过 {OrgSyncRun.MaxTriggerTypeLength} 字");
    }
}

/// <summary>探针参数校验。</summary>
public sealed class ProbeOrgSyncSourceCommandValidator : AbstractValidator<ProbeOrgSyncSourceCommand>
{
    public ProbeOrgSyncSourceCommandValidator()
    {
        RuleFor(x => x.SourceId).GreaterThan(0).WithMessage("同步源主键不能为空");
    }
}
