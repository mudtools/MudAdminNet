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

/// <summary>发布表单（PUT /workflow/form/publish/{id}；发布最新草稿版本）</summary>
public sealed record PublishFlowFormCommand(long Id) : ICommand<bool>, ITransactionalCommand;

/// <summary>发布表单：先校验 rule 结构，再发布最新草稿版本并固定为当前版本</summary>
public sealed class PublishFlowFormCommandHandler(IFlowFormRepository forms, WorkflowFormPublishService publishService)
    : ICommandHandler<PublishFlowFormCommand, bool>
{
    public async ValueTask<bool> Handle(PublishFlowFormCommand command, CancellationToken cancellationToken)
    {
        var form = await forms.GetAsync(command.Id, cancellationToken)
                   ?? throw new ServiceException("表单不存在");
        var draft = (await forms.GetVersionsAsync(form.Id, cancellationToken))
            .Where(version => version.IsDraft()).MaxBy(version => version.Version);
        if (draft is null)
        {
            throw new DomainException(form.IsPublish switch
            {
                FlowForm.Published => "表单已发布，不能重复发布",
                FlowForm.Invalid => "表单已失效，不能发布",
                _ => "表单内容为空，不能发布"
            });
        }
        await publishService.PublishAsync(form.Id, draft.Id, null, cancellationToken);
        return true;
    }
}

/// <summary>失效表单（PUT /workflow/form/invalid/{id}；被引用时拒绝）</summary>
public sealed record InvalidateFlowFormCommand(long Id) : ICommand<bool>, ITransactionalCommand;

/// <summary>失效表单：被已发布定义/实例引用时拒绝</summary>
public sealed class InvalidateFlowFormCommandHandler(IFlowFormRepository forms)
    : ICommandHandler<InvalidateFlowFormCommand, bool>
{
    public async ValueTask<bool> Handle(InvalidateFlowFormCommand command, CancellationToken cancellationToken)
    {
        var form = await forms.GetAsync(command.Id, cancellationToken) ?? throw new ServiceException("表单不存在");
        if (await forms.HasPublishedReferenceAsync(form.Id, cancellationToken)
            || await forms.HasInstanceReferenceAsync(form.Id, cancellationToken))
        {
            throw new DomainException($"表单「{form.FormName}」已被流程引用，不能失效");
        }
        var current = await forms.GetCurrentVersionAsync(form, cancellationToken);
        form.Invalidate();
        var updated = await forms.InvalidateAsync(form, current, cancellationToken);
        if (updated)
        {
            AggregateEvents.MarkSaved(form);
        }
        return updated;
    }
}

/// <summary>复制为新版本草稿（POST /workflow/form/copy/{id}）</summary>
public sealed record CopyFlowFormCommand(long Id) : ICommand<long>, ITransactionalCommand;

/// <summary>复制为新版本草稿：以当前发布版本为模板，版本号在表头内递增</summary>
public sealed class CopyFlowFormCommandHandler(IFlowFormRepository forms)
    : ICommandHandler<CopyFlowFormCommand, long>
{
    public async ValueTask<long> Handle(CopyFlowFormCommand command, CancellationToken cancellationToken)
    {
        var form = await forms.GetAsync(command.Id, cancellationToken) ?? throw new ServiceException("表单不存在");
        if (form.IsPublish == FlowForm.Invalid)
        {
            throw new DomainException("表单已失效，不能复制新版本");
        }
        var versions = await forms.GetVersionsAsync(form.Id, cancellationToken);
        if (versions.Any(version => version.IsDraft()))
        {
            throw new DomainException("已存在未发布草稿版本，请先发布或删除草稿后再复制");
        }
        var source = versions.FirstOrDefault(version => version.Id == form.CurrentVersionId)
                     ?? versions.MaxBy(version => version.Version)
                     ?? throw new DomainException("表单尚无内容，无法复制新版本");
        var copy = FlowFormVersionRecord.CreateDraft(form.Id,
            FlowFormVersion.Next(versions.Select(version => version.Version)), source.FormContent);
        await forms.AddVersionAsync(copy, cancellationToken);
        AggregateEvents.MarkSaved(form);
        return form.Id;
    }
}
