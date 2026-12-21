using FluentValidation;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Application.System;

public sealed class SysAiPromptBoValidator : AbstractValidator<SysAiPromptBo>
{
    public SysAiPromptBoValidator()
    {
        RuleFor(x => x.PromptKey)
            .NotEmpty().WithMessage("提示词标识不能为空")
            .Must(SysAiPrompt.IsValidKey).WithMessage("提示词标识格式不合法");
        RuleFor(x => x.Name).NotEmpty().WithMessage("提示词名称不能为空")
            .MaximumLength(SysAiPrompt.MaxNameLength).WithMessage("提示词名称过长");
        RuleFor(x => x.Content).NotEmpty().WithMessage("提示词正文不能为空")
            .MaximumLength(SysAiPrompt.MaxContentLength).WithMessage("提示词正文过长");
        RuleFor(x => x.Remark).MaximumLength(SysAiPrompt.MaxRemarkLength).WithMessage("备注过长");
    }
}

public sealed class AddSysAiPromptCommandValidator : AbstractValidator<AddSysAiPromptCommand>
{
    public AddSysAiPromptCommandValidator()
        => RuleFor(x => x.Body).SetValidator(new SysAiPromptBoValidator());
}

public sealed class UpdateSysAiPromptCommandValidator : AbstractValidator<UpdateSysAiPromptCommand>
{
    public UpdateSysAiPromptCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new SysAiPromptBoValidator());
        RuleFor(x => x.Body.Id).NotNull().WithMessage("提示词主键不能为空");
        RuleFor(x => x.Body.Version).NotNull().WithMessage("数据版本不能为空，请刷新后重试")
            .GreaterThanOrEqualTo(1).WithMessage("数据版本非法，请刷新后重试");
    }
}

public sealed class DeleteSysAiPromptCommandValidator : AbstractValidator<DeleteSysAiPromptCommand>
{
    public DeleteSysAiPromptCommandValidator()
    {
        RuleFor(x => x.Ids).NotEmpty().WithMessage("请至少选择一个提示词");
        RuleFor(x => x.Versions).NotEmpty().WithMessage("删除版本不能为空");
        RuleFor(x => x).Must(x => x.Ids.Length == x.Versions.Length)
            .WithMessage("提示词主键与版本数量不一致");
        RuleForEach(x => x.Versions).GreaterThanOrEqualTo(1).WithMessage("数据版本非法");
    }
}

public sealed class SysAiAgentBoValidator : AbstractValidator<SysAiAgentBo>
{
    public SysAiAgentBoValidator()
    {
        RuleFor(x => x.AgentKey).NotEmpty().WithMessage("智能体标识不能为空")
            .Must(SysAiAgent.IsValidKey).WithMessage("智能体标识格式不合法");
        RuleFor(x => x.Name).NotEmpty().WithMessage("智能体名称不能为空")
            .MaximumLength(SysAiAgent.MaxNameLength).WithMessage("智能体名称过长");
        RuleFor(x => x.Description).MaximumLength(SysAiAgent.MaxDescriptionLength).WithMessage("智能体说明过长");
        RuleFor(x => x.Status).Must(static value => string.IsNullOrWhiteSpace(value)
                || value.Trim() == SystemConstants.Normal || value.Trim() == SystemConstants.Disable)
            .WithMessage("智能体状态只支持 0（启用）或 1（停用）");
        RuleFor(x => x.VisibleDomains).Must(AiAgentValidatorRules.IsValidVisibleDomains)
            .WithMessage(AiAgentValidatorRules.VisibleDomainsMessage);
    }
}

/// <summary>智能体适用端校验共用规则（新增/修改/草稿保存一致）。</summary>
internal static class AiAgentValidatorRules
{
    public const string VisibleDomainsMessage = "智能体适用端只支持 admin/biz/app，多个用逗号分隔";

    /// <summary>空值合法（保持原值或回落默认）；非空必须全部落在支持集合内。</summary>
    public static bool IsValidVisibleDomains(string? value)
    {
        try
        {
            _ = SysAiAgent.NormalizeVisibleDomains(value);
            return true;
        }
        catch (MudAdmin.SharedKernel.Exceptions.DomainException)
        {
            return false;
        }
    }
}

public sealed class AddSysAiAgentCommandValidator : AbstractValidator<AddSysAiAgentCommand>
{
    public AddSysAiAgentCommandValidator()
        => RuleFor(x => x.Body).SetValidator(new SysAiAgentBoValidator());
}

public sealed class UpdateSysAiAgentCommandValidator : AbstractValidator<UpdateSysAiAgentCommand>
{
    public UpdateSysAiAgentCommandValidator()
    {
        RuleFor(x => x.Body).SetValidator(new SysAiAgentBoValidator());
        RuleFor(x => x.Body.Id).NotNull().WithMessage("智能体主键不能为空");
        RuleFor(x => x.Body.Version).NotNull().WithMessage("数据版本不能为空，请刷新后重试")
            .GreaterThanOrEqualTo(1).WithMessage("数据版本非法，请刷新后重试");
    }
}

public sealed class DeleteSysAiAgentCommandValidator : AbstractValidator<DeleteSysAiAgentCommand>
{
    public DeleteSysAiAgentCommandValidator()
    {
        RuleFor(x => x.Ids).NotEmpty().WithMessage("请至少选择一个智能体");
        RuleFor(x => x.Versions).NotEmpty().WithMessage("删除版本不能为空");
        RuleFor(x => x).Must(x => x.Ids.Length == x.Versions.Length)
            .WithMessage("智能体主键与版本数量不一致");
        RuleForEach(x => x.Versions).GreaterThanOrEqualTo(1).WithMessage("数据版本非法");
    }
}

public sealed class CreateSysAiAgentDraftCommandValidator : AbstractValidator<CreateSysAiAgentDraftCommand>
{
    public CreateSysAiAgentDraftCommandValidator()
    {
        RuleFor(x => x.Body.AgentId).Null().WithMessage("新增草稿不能指定现有智能体");
        RuleFor(x => x.Body.AgentVersionId).Null().WithMessage("新增草稿不能指定现有版本");
        RuleFor(x => x.Body.AgentKey).NotEmpty().WithMessage("智能体标识不能为空")
            .Must(SysAiAgent.IsValidKey).WithMessage("智能体标识格式不合法");
        RuleFor(x => x.Body.Name).NotEmpty().WithMessage("智能体名称不能为空")
            .MaximumLength(SysAiAgent.MaxNameLength).WithMessage("智能体名称过长");
        RuleFor(x => x.Body.Description).MaximumLength(SysAiAgent.MaxDescriptionLength).WithMessage("智能体说明过长");
        RuleFor(x => x.Body.Status).Must(static value => string.IsNullOrWhiteSpace(value)
                || value.Trim() == SystemConstants.Normal || value.Trim() == SystemConstants.Disable)
            .WithMessage("智能体状态只支持 0（启用）或 1（停用）");
        RuleFor(x => x.Body.VisibleDomains).Must(AiAgentValidatorRules.IsValidVisibleDomains)
            .WithMessage(AiAgentValidatorRules.VisibleDomainsMessage);
        RuleFor(x => x.Body).Must(x => x.Config is not null || !string.IsNullOrWhiteSpace(x.ConfigJson))
            .WithMessage("智能体配置不能为空");
        RuleFor(x => x.Body.ConfigJson).MaximumLength(200_000).WithMessage("智能体配置 JSON 过长");
        RuleForEach(x => x.Body.KnowledgeIds!).GreaterThan(0).When(x => x.Body.KnowledgeIds is not null)
            .WithMessage("知识库标识必须大于零");
    }
}

public sealed class UpdateSysAiAgentDraftCommandValidator : AbstractValidator<UpdateSysAiAgentDraftCommand>
{
    public UpdateSysAiAgentDraftCommandValidator()
    {
        RuleFor(x => x.Body.AgentId).NotNull().WithMessage("修改草稿必须指定智能体主键");
        RuleFor(x => x.Body.AgentKey).Must(static value => string.IsNullOrWhiteSpace(value) || SysAiAgent.IsValidKey(value))
            .WithMessage("智能体标识格式不合法");
        RuleFor(x => x.Body.Name).Must(static value => string.IsNullOrWhiteSpace(value) || value.Trim().Length <= SysAiAgent.MaxNameLength)
            .WithMessage("智能体名称过长");
        RuleFor(x => x.Body.Description).MaximumLength(SysAiAgent.MaxDescriptionLength).WithMessage("智能体说明过长");
        RuleFor(x => x.Body.Status).Must(static value => string.IsNullOrWhiteSpace(value)
                || value.Trim() == SystemConstants.Normal || value.Trim() == SystemConstants.Disable)
            .WithMessage("智能体状态只支持 0（启用）或 1（停用）");
        RuleFor(x => x.Body.VisibleDomains).Must(AiAgentValidatorRules.IsValidVisibleDomains)
            .WithMessage(AiAgentValidatorRules.VisibleDomainsMessage);
        RuleFor(x => x.Body).Must(x => x.Config is not null || !string.IsNullOrWhiteSpace(x.ConfigJson))
            .WithMessage("智能体配置不能为空");
        RuleFor(x => x.Body.ConfigJson).MaximumLength(200_000).WithMessage("智能体配置 JSON 过长");
        RuleFor(x => x.Body.Version).NotNull().WithMessage("数据版本不能为空，请刷新后重试")
            .GreaterThanOrEqualTo(1).WithMessage("数据版本非法，请刷新后重试");
        RuleFor(x => x.Body.DraftVersion).GreaterThanOrEqualTo(1).When(x => x.Body.DraftVersion.HasValue)
            .WithMessage("草稿版本非法");
        RuleForEach(x => x.Body.KnowledgeIds!).GreaterThan(0).When(x => x.Body.KnowledgeIds is not null)
            .WithMessage("知识库标识必须大于零");
    }
}

public sealed class PublishSysAiAgentCommandValidator : AbstractValidator<PublishSysAiAgentCommand>
{
    public PublishSysAiAgentCommandValidator()
    {
        RuleFor(x => x.AgentId).GreaterThan(0).WithMessage("智能体主键必须大于零");
        RuleFor(x => x.AgentVersionId).GreaterThan(0).WithMessage("智能体版本主键必须大于零");
        RuleFor(x => x.Version).GreaterThanOrEqualTo(1).WithMessage("数据版本非法，请刷新后重试");
    }
}

public sealed class RollbackSysAiAgentCommandValidator : AbstractValidator<RollbackSysAiAgentCommand>
{
    public RollbackSysAiAgentCommandValidator()
    {
        RuleFor(x => x.AgentId).GreaterThan(0).WithMessage("智能体主键必须大于零");
        RuleFor(x => x.SourceVersionId).GreaterThan(0).WithMessage("回滚源版本主键必须大于零");
        RuleFor(x => x.AgentVersion).GreaterThanOrEqualTo(1).WithMessage("智能体数据版本非法，请刷新后重试");
    }
}

public sealed class ArchiveSysAiAgentCommandValidator : AbstractValidator<ArchiveSysAiAgentCommand>
{
    public ArchiveSysAiAgentCommandValidator()
    {
        RuleFor(x => x.AgentId).GreaterThan(0).WithMessage("智能体主键必须大于零");
        RuleFor(x => x.AgentVersionId).GreaterThan(0).WithMessage("智能体版本主键必须大于零");
        RuleFor(x => x.Version).GreaterThanOrEqualTo(1).WithMessage("版本数据版本非法，请刷新后重试");
    }
}

public sealed class DiscardSysAiAgentDraftCommandValidator : AbstractValidator<DiscardSysAiAgentDraftCommand>
{
    public DiscardSysAiAgentDraftCommandValidator()
    {
        RuleFor(x => x.AgentId).GreaterThan(0).WithMessage("智能体主键必须大于零");
        RuleFor(x => x.AgentVersionId).GreaterThan(0).WithMessage("智能体版本主键必须大于零");
        RuleFor(x => x.Version).GreaterThanOrEqualTo(1).WithMessage("版本数据版本非法，请刷新后重试");
    }
}
