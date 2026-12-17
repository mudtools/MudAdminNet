using System.Globalization;

using FluentValidation;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>保存表单内容（源 POST /workflow/designer/form-content；仅草稿版本可改结构）</summary>
public sealed record SaveFormContentCommand(FlowFormContentBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>保存表单内容处理器：领域方法做状态校验，保存前校验 rule 结构白名单与远程数据源登记</summary>
public sealed class SaveFormContentCommandHandler(IFlowFormRepository forms,
    IEnumerable<IRemoteOptionSource> remoteSources)
    : ICommandHandler<SaveFormContentCommand, object?>
{
    public async ValueTask<object?> Handle(SaveFormContentCommand command, CancellationToken cancellationToken)
    {
        var id = command.Body.Id ?? throw new ServiceException("表单id不能为空");
        var form = await forms.GetAsync(id, cancellationToken) ?? throw new ServiceException("表单不存在");
        if (form.IsPublish == FlowForm.Invalid)
        {
            throw new DomainException("表单已失效，不能修改表单内容");
        }
        // 工作版本 = 最新草稿（若有），否则当前发布版本（已发布会被领域方法拒绝）
        var version = await forms.GetWorkingVersionAsync(id, cancellationToken)
                      ?? throw new ServiceException("表单版本不存在");
        if (form.FormType == FlowForm.TypeInternal)
        {
            WorkflowFormRuleValidator.ValidateSchema(command.Body.FormContent, RemoteOptionSources.Registered(remoteSources));
        }
        version.SaveContent(command.Body.FormContent);
        if (!await forms.SaveVersionContentAsync(version, version.FormContent, cancellationToken))
        {
            throw new ConcurrencyConflictException("表单草稿已被其他操作修改，请刷新后重试");
        }
        return null;
    }
}

/// <summary>新增表单草稿（POST /workflow/form）</summary>
public sealed record AddFlowFormCommand(FlowFormBo Body) : ICommand<long>, ITransactionalCommand;

/// <summary>新增表单草稿：编码唯一，初始草稿版本号为 1</summary>
public sealed class AddFlowFormCommandHandler(IFlowFormRepository forms,
    IEnumerable<IRemoteOptionSource> remoteSources)
    : ICommandHandler<AddFlowFormCommand, long>
{
    public async ValueTask<long> Handle(AddFlowFormCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var form = FlowForm.Create(body.FormCode ?? string.Empty, body.FormName ?? string.Empty,
            body.FormType ?? FlowForm.TypeInternal, body.FormPath, body.Ext, body.CategoryId);
        if (await forms.FormCodeExistsAsync(form.FormCode!, null, cancellationToken))
        {
            throw new DomainException($"表单编码 {form.FormCode} 已存在");
        }
        var version = FlowFormVersionRecord.CreateDraft(0, 1, null);
        if (form.FormType == FlowForm.TypeInternal && !string.IsNullOrWhiteSpace(body.FormContent))
        {
            WorkflowFormRuleValidator.ValidateSchema(body.FormContent, RemoteOptionSources.Registered(remoteSources));
            version.SaveContent(body.FormContent);
        }
        await forms.AddAsync(form, version, cancellationToken);
        AggregateEvents.MarkSaved(form);
        return form.Id;
    }
}

/// <summary>修改表单基础信息（PUT /workflow/form）</summary>
public sealed record UpdateFlowFormCommand(FlowFormBo Body) : ICommand<bool>, ITransactionalCommand;

/// <summary>修改表单基础信息（已失效不可改）</summary>
public sealed class UpdateFlowFormCommandHandler(IFlowFormRepository forms)
    : ICommandHandler<UpdateFlowFormCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateFlowFormCommand command, CancellationToken cancellationToken)
    {
        var id = command.Body.Id ?? throw new DomainException("表单id不能为空");
        var form = await forms.GetAsync(id, cancellationToken) ?? throw new ServiceException("表单不存在");
        form.UpdateBasicInfo(command.Body.FormName, command.Body.FormType ?? form.FormType,
            command.Body.FormPath, command.Body.Ext, command.Body.CategoryId);
        var updated = await forms.UpdateAsync(form, cancellationToken);
        if (updated)
        {
            AggregateEvents.MarkSaved(form);
        }
        return updated;
    }
}

/// <summary>批量删除表单（DELETE /workflow/form/{ids}；从未发布删整表，已发布只删草稿版本）</summary>
public sealed record DeleteFlowFormCommand(long[] Ids) : ICommand<int>, ITransactionalCommand;

/// <summary>
/// 批量删除：从未发布的表头连同版本整表删除；已发布表单只删最新草稿版本（发布版本只能保留用于历史展示）。
/// </summary>
public sealed class DeleteFlowFormCommandHandler(IFlowFormRepository forms)
    : ICommandHandler<DeleteFlowFormCommand, int>
{
    public async ValueTask<int> Handle(DeleteFlowFormCommand command, CancellationToken cancellationToken)
    {
        if (command.Ids.Length == 0)
        {
            throw new DomainException("表单id不能为空");
        }

        var headerIds = new List<long>();
        var draftVersionFormIds = new List<long>();
        foreach (var id in command.Ids)
        {
            var form = await forms.GetAsync(id, cancellationToken) ?? throw new ServiceException("表单不存在");
            if (form.IsPublish == FlowForm.Draft)
            {
                if (await forms.HasPublishedReferenceAsync(id, cancellationToken)
                    || await forms.HasInstanceReferenceAsync(id, cancellationToken))
                {
                    throw new DomainException($"表单「{form.FormName}」已被流程引用，不能删除");
                }
                headerIds.Add(id);
                continue;
            }
            var hasDraft = (await forms.GetVersionsAsync(id, cancellationToken))
                .Any(version => version.IsDraft());
            if (!hasDraft)
            {
                throw new DomainException($"表单「{form.FormName}」已发布或已失效，只能保留用于历史展示");
            }
            draftVersionFormIds.Add(id);
        }

        var deleted = 0;
        if (headerIds.Count > 0)
        {
            deleted += await forms.DeleteDraftsAsync(headerIds.ToArray(), cancellationToken);
        }
        foreach (var id in draftVersionFormIds)
        {
            deleted += await forms.DeleteDraftVersionsAsync(id, cancellationToken);
        }
        return deleted;
    }
}

/// <summary>保存表单内容校验：主键必填</summary>
public sealed class SaveFormContentCommandValidator : AbstractValidator<SaveFormContentCommand>
{
    public SaveFormContentCommandValidator()
    {
        RuleFor(x => x.Body.Id).NotNull().GreaterThan(0).WithMessage("表单id不能为空");
    }
}

/// <summary>新增表单校验：编码/名称必填，类型必须在枚举内</summary>
public sealed class AddFlowFormCommandValidator : AbstractValidator<AddFlowFormCommand>
{
    public AddFlowFormCommandValidator()
    {
        RuleFor(x => x.Body.FormCode).NotEmpty().WithMessage("表单编码不能为空");
        RuleFor(x => x.Body.FormName).NotEmpty().WithMessage("表单名称不能为空");
        RuleFor(x => x.Body.FormType).Must(type => type is null or FlowForm.TypeInternal or FlowForm.TypeBusiness)
            .WithMessage("不支持的表单类型");
    }
}

/// <summary>修改表单校验：主键必填</summary>
public sealed class UpdateFlowFormCommandValidator : AbstractValidator<UpdateFlowFormCommand>
{
    public UpdateFlowFormCommandValidator()
    {
        RuleFor(x => x.Body.Id).NotNull().GreaterThan(0).WithMessage("表单id不能为空");
    }
}

/// <summary>已登记的可引用远程数据源键（保存/发布时校验 sourceKey，运行时由适配器再次兜底）</summary>
internal static class RemoteOptionSources
{
    public static IReadOnlyCollection<string> Registered(IEnumerable<IRemoteOptionSource> sources)
        => sources.SelectMany(source => source.Sources)
            .Select(info => info.SourceKey)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
}
