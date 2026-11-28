using System.Globalization;

using FluentValidation;

using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

// 表单库写侧：表头只做生命周期，结构在版本行；Handler 只做加载、端口编排与事务边界（ITransactionalCommand）。

/// <summary>保存表单内容（源 POST /workflow/designer/form-content；仅草稿版本可改结构）</summary>
public sealed record SaveFormContentCommand(FlowFormContentBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>新增表单草稿（POST /workflow/form）</summary>
public sealed record AddFlowFormCommand(FlowFormBo Body) : ICommand<long>, ITransactionalCommand;

/// <summary>修改表单基础信息（PUT /workflow/form）</summary>
public sealed record UpdateFlowFormCommand(FlowFormBo Body) : ICommand<bool>, ITransactionalCommand;

/// <summary>批量删除表单（DELETE /workflow/form/{ids}；从未发布删整表，已发布只删草稿版本）</summary>
public sealed record DeleteFlowFormCommand(long[] Ids) : ICommand<int>, ITransactionalCommand;

/// <summary>发布表单（PUT /workflow/form/publish/{id}；发布最新草稿版本）</summary>
public sealed record PublishFlowFormCommand(long Id) : ICommand<bool>, ITransactionalCommand;

/// <summary>失效表单（PUT /workflow/form/invalid/{id}；被引用时拒绝）</summary>
public sealed record InvalidateFlowFormCommand(long Id) : ICommand<bool>, ITransactionalCommand;

/// <summary>复制为新版本草稿（POST /workflow/form/copy/{id}）</summary>
public sealed record CopyFlowFormCommand(long Id) : ICommand<long>, ITransactionalCommand;

/// <summary>
/// 在线表单发起（POST /workflow/form/start）：校验表单 → 生成业务 id → 启动实例 → 完成申请任务。
/// 复用 <see cref="WorkflowEngine.StartAsync"/>，不新写引擎逻辑。
/// </summary>
public sealed record StartOnlineFormFlowCommand(OnlineFormStartBo Body) : ICommand<FlowStartVo>, ITransactionalCommand;

/// <summary>
/// 通用表单办理（源 POST /workflow/designer/execute/handle）：
/// 表单数据以流程变量 <c>formData</c> 写入实例与历史任务，随后按 skipType 流转；
/// 返回办理后的实例（源端返回 Instance）。
/// </summary>
public sealed record ExecuteFlowFormCommand(long TaskId, string? SkipType, string? Message, string? NodeCode,
    FlowExecuteHandleBo Body, int? ExpectedVersion = null, string? IdempotencyKey = null)
    : ICommand<object?>, ITransactionalCommand;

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

/// <summary>发布表单：先校验 rule 结构，再发布最新草稿版本并固定为当前版本</summary>
public sealed class PublishFlowFormCommandHandler(IFlowFormRepository forms, TimeProvider timeProvider,
    IEnumerable<IRemoteOptionSource> remoteSources, IBillCodeGenerator billCodes)
    : ICommandHandler<PublishFlowFormCommand, bool>
{
    public async ValueTask<bool> Handle(PublishFlowFormCommand command, CancellationToken cancellationToken)
    {
        var form = await forms.GetAsync(command.Id, cancellationToken) ?? throw new ServiceException("表单不存在");
        var versions = await forms.GetVersionsAsync(form.Id, cancellationToken);
        var draft = versions.Where(version => version.IsDraft()).MaxBy(version => version.Version);
        if (draft is null)
        {
            throw new DomainException(form.IsPublish switch
            {
                FlowForm.Published => "表单已发布，不能重复发布",
                FlowForm.Invalid => "表单已失效，不能发布",
                _ => "表单内容为空，不能发布"
            });
        }
        if (form.FormType == FlowForm.TypeInternal)
        {
            WorkflowFormRuleValidator.ValidateSchema(draft.FormContent, RemoteOptionSources.Registered(remoteSources));
            // 单据编号规则在草稿阶段允许为空，发布前必须可用（停用/不存在的规则直接拒绝）
            await WorkflowFormBillCodes.EnsurePublishableAsync(draft.FormContent, billCodes, cancellationToken);
        }
        var expected = new FlowFormPublishExpected(form.IsPublish, form.CurrentVersionId, form.UpdateTime);
        draft.Publish(timeProvider.GetUtcNow().UtcDateTime);
        form.MarkPublished(draft.Id);
        var updated = await forms.PublishAsync(form, draft, expected, cancellationToken);
        if (updated)
        {
            AggregateEvents.MarkSaved(form);
        }
        return updated;
    }
}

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

/// <summary>已登记的可引用远程数据源键（保存/发布时校验 sourceKey，运行时由适配器再次兜底）</summary>
internal static class RemoteOptionSources
{
    public static IReadOnlyCollection<string> Registered(IEnumerable<IRemoteOptionSource> sources)
        => sources.SelectMany(source => source.Sources)
            .Select(info => info.SourceKey)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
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

/// <summary>
/// 通用表单办理处理器：表单数据落 formData 变量后复用引擎办理语义；
/// 办理前按节点字段权限剥离 hidden、覆盖 readonly（服务端兜底，前端渲染只是第一道）。
/// 表单结构按实例固化的 form_version_id 加载，历史单据不受后续表单升级影响。
/// </summary>
public sealed class ExecuteFlowFormCommandHandler(
    IWorkflowInstanceFacade facade,
    IFlowEngineRepository runtime,
    IFlowDefinitionRepository definitions,
    IFlowFormRepository forms,
    IFlowFormDataRepository formDataRepository,
    WorkflowTaskAccessGuard taskGuard,
    WorkflowFormAttachmentGuard attachmentGuard,
    IBillCodeGenerator billCodes,
    ILogger<ExecuteFlowFormCommandHandler> logger,
    FlowTaskWriteCoordinator writes)
    : ICommandHandler<ExecuteFlowFormCommand, object?>
{
    public async ValueTask<object?> Handle(ExecuteFlowFormCommand command, CancellationToken cancellationToken)
        => await writes.ExecuteAsync<object?>(command.TaskId, command.ExpectedVersion, command.IdempotencyKey,
            "executeForm", new
            {
                command.SkipType,
                command.Message,
                command.NodeCode,
                command.Body
            }, async ct => await ExecuteCoreAsync(command, ct), cancellationToken);

    private async ValueTask<object?> ExecuteCoreAsync(ExecuteFlowFormCommand command, CancellationToken cancellationToken)
    {
        // 先做只读授权与运行态守卫，确保非办理人不会触发取号、附件查询、公式或投影写入
        var (task, instance, _) = await taskGuard.EnsureAsync(command.TaskId, cancellationToken);
        var definition = await definitions.GetAsync(instance.DefinitionId, cancellationToken)
                         ?? throw new ServiceException(WorkflowMessages.DefinitionNotFound);
        var node = (await definitions.GetNodesAsync(definition.Id, cancellationToken))
            .FirstOrDefault(item => item.NodeCode == task.NodeCode);

        var body = command.Body ?? new FlowExecuteHandleBo();
        var formData = body.PreserveFormData
            ? WorkflowFormRuleValidator.ToDataDictionary(WorkflowVariables.ReadFormData(instance.Variable))
            : body.FormData;
        FlowForm? onlineForm = null;
        FlowFormVersionRecord? onlineVersion = null;
        // 任务行绑定快照即生效绑定（发起时已把定义级默认落到开始节点）
        var binding = WorkflowFormBinding.FromStorage(task.FormBinding);
        if (binding.IsOnline && binding.FormId is { } id)
        {
            var form = await forms.GetAsync(id, cancellationToken) ?? throw new ServiceException("表单不存在");
            if (form.FormType == FlowForm.TypeInternal)
            {
                onlineForm = form;
                onlineVersion = await ResolveInstanceVersionAsync(forms, formDataRepository, form, task.InstanceId,
                                     cancellationToken)
                                 ?? throw new ServiceException("表单版本不存在");
                var previous = WorkflowFormRuleValidator.ToDataDictionary(
                    WorkflowVariables.ReadFormData(instance.Variable));
                var permissions = WorkflowFormFieldPermissionConfig.Parse(node);
                if (permissions.Count > 0)
                {
                    formData = WorkflowFormRuleValidator.ApplyFieldPermissions(formData, permissions, previous);
                }
                // 声明式联动先于数据校验：隐藏字段剥离、required 追加、disabled 回填历史值
                var controls = WorkflowFormRuleValidator.ApplyDeclarativeControls(onlineVersion.FormContent,
                    formData, previous);
                var hiddenFields = WorkflowFormFieldPermissionConfig.FieldsWithMode(node,
                        WorkflowFormFieldPermissionConfig.Hidden)
                    .Concat(controls.Hidden).ToArray();
                var requiredFields = WorkflowFormFieldPermissionConfig.FieldsWithMode(node,
                        WorkflowFormFieldPermissionConfig.Required)
                    .Concat(controls.Required).ToArray();
                // 公式先于数据校验：服务端重算覆盖客户端值（strict 模式反向校验客户端口径）
                WorkflowFormRuleValidator.ApplyCalculations(onlineVersion.FormContent, formData, hiddenFields);
                // 单据编号只沿用历史值，办理环节不允许改号；历史缺失时补生成一次
                formData = await WorkflowFormBillCodes.PreserveAsync(onlineVersion.FormContent, formData, hiddenFields,
                    previous, billCodes, logger, cancellationToken);
                WorkflowFormRuleValidator.ValidateData(onlineVersion.FormContent, formData, hiddenFields,
                    requiredFields, controls.Rows);
                await attachmentGuard.ValidateAsync(onlineVersion.FormContent, formData, previous, cancellationToken);
            }
        }

        Dictionary<string, object?>? variables = formData is null
            ? null
            : new Dictionary<string, object?> { [WorkflowVariables.FormData] = formData };

        await facade.CompleteAsync(new FlowCompleteBo
        {
            TaskId = command.TaskId,
            SkipType = command.SkipType,
            Message = command.Message,
            TargetNodeCode = command.NodeCode,
            Variables = variables,
            FileId = body.FileId,
            FlowCopyList = body.FlowCopyList,
            AssigneeMap = body.AssigneeMap,
            MessageType = body.MessageType,
            Notice = body.Notice
        }, cancellationToken);

        var updated = await runtime.GetInstanceAsync(task.InstanceId, cancellationToken);
        // 单据投影与实例变量同事务落库（PASS/REJECT 都写；终止/撤销不经本链路，无需同步）
        if (onlineForm is not null && onlineVersion is not null && updated is not null)
        {
            await formDataRepository.UpsertAsync(new FlowFormData
            {
                FormId = onlineForm.Id,
                FormVersionId = onlineVersion.Id,
                DefinitionId = definition.Id,
                InstanceId = task.InstanceId,
                BusinessId = updated.BusinessId,
                BusinessTitle = updated.BusinessTitle,
                Data = WorkflowVariables.SerializeFormData(updated.Variable)
            }, cancellationToken);
        }
        return updated;
    }

    /// <summary>只加载实例固化的表单版本；投影或版本缺失时拒绝，不回退到当前发布版/草稿</summary>
    internal static async Task<FlowFormVersionRecord?> ResolveInstanceVersionAsync(IFlowFormRepository forms,
        IFlowFormDataRepository formDataRepository, FlowForm form, long instanceId, CancellationToken ct)
    {
        var data = await formDataRepository.GetByInstanceAsync(instanceId, ct);
        if (data is null || data.FormId != form.Id)
        {
            return null;
        }
        var frozen = await forms.GetVersionAsync(data.FormVersionId, ct);
        return frozen?.FormId == form.Id ? frozen : null;
    }
}

/// <summary>
/// 在线表单发起处理器：定义/表单状态校验 → 生成业务 id → 启动实例 → 完成申请任务。
/// 业务 id 由服务端生成，避免前端传重复值造成实例冲突；发起时固化当前发布版本到单据投影。
/// </summary>
public sealed class StartOnlineFormFlowCommandHandler(
    IWorkflowInstanceFacade facade,
    IFlowEngineRepository runtime,
    IFlowDefinitionRepository definitions,
    IIdGenerator idGenerator,
    WorkflowFormStartService formStarts)
    : ICommandHandler<StartOnlineFormFlowCommand, FlowStartVo>
{
    public async ValueTask<FlowStartVo> Handle(StartOnlineFormFlowCommand command,
        CancellationToken cancellationToken)
    {
        var body = command.Body;
        var definitionId = body.DefinitionId ?? throw new DomainException("流程定义id不能为空");
        var definition = await definitions.GetAsync(definitionId, cancellationToken)
                         ?? throw new ServiceException(WorkflowMessages.DefinitionNotFound);
        if (definition.IsPublish != WorkflowPublishStatus.Published)
        {
            throw new DomainException("流程定义未发布，不能发起");
        }
        if (definition.ActivityStatus != WorkflowActivityStatus.Active)
        {
            throw new DomainException("流程定义已挂起，不允许发起");
        }

        var nodes = await definitions.GetNodesAsync(definition.Id, cancellationToken);
        var skips = await definitions.GetSkipsAsync(definition.Id, cancellationToken);
        var applyNode = WorkflowPath.ResolveApplyNode(nodes, skips);

        var binding = WorkflowFormBinding.ResolveForStart(applyNode);
        if (!binding.IsOnline || binding.FormId is not { })
        {
            throw new DomainException(binding.IsBusiness
                ? "该流程绑定的是业务表单，请使用业务页面发起"
                : "该流程未绑定在线表单，请使用业务页面发起");
        }
        var preparation = await formStarts.PrepareAsync(definition, applyNode,
            new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
            {
                [WorkflowVariables.FormData] = body.FormData
            }, ct: cancellationToken)
            ?? throw new DomainException("该流程未绑定在线表单，请使用业务页面发起");

        // 可读业务单号：{form_code}-{雪花}，同时作为实例 business_id 与单据投影主键关联字段
        var businessId = $"{preparation.Form.FormCode}-{idGenerator.NextId().ToString(CultureInfo.InvariantCulture)}";
        var variables = preparation.Variables;
        var instanceId = await facade.StartPreparedAsync(new FlowStartBo
        {
            DefinitionId = definition.Id,
            BusinessId = businessId,
            BusinessTitle = body.BusinessTitle,
            Variables = variables
        }, preparation, cancellationToken);

        var tasks = await runtime.GetTasksAsync(instanceId, cancellationToken);
        var applyTask = tasks.OrderBy(task => task.CreateTime).FirstOrDefault();
        if (applyTask is not null)
        {
            await facade.CompleteAsync(new FlowCompleteBo
            {
                TaskId = applyTask.Id,
                SkipType = WorkflowSkipType.Pass,
                FileId = body.FileId,
                FlowCopyList = body.FlowCopyList
            }, cancellationToken);
        }

        await formStarts.ProjectAsync(definition, instanceId, businessId, preparation, cancellationToken);

        return new FlowStartVo
        {
            ProcessInstanceId = instanceId,
            TaskId = applyTask?.Id
        };
    }
}

/// <summary>在线表单发起校验：定义必填、标题必填（实例列表按标题展示）</summary>
public sealed class StartOnlineFormFlowCommandValidator : AbstractValidator<StartOnlineFormFlowCommand>
{
    public StartOnlineFormFlowCommandValidator()
    {
        RuleFor(x => x.Body.DefinitionId).NotNull().GreaterThan(0).WithMessage("流程定义id不能为空");
        RuleFor(x => x.Body.BusinessTitle).NotEmpty().WithMessage("流程标题不能为空");
        RuleFor(x => x.Body.BusinessTitle).MaximumLength(1000).WithMessage("流程标题不能超过1000个字符");
    }
}
