using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Modules.Workflow.Application.Configuration;
using MudAdmin.Modules.Workflow.Application.Definitions;
using MudAdmin.Modules.Workflow.Application.Forms;
using MudAdmin.Modules.Workflow.Application.Integration;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application.Definitions;

/// <summary>
/// 发布流程定义
/// 办理人齐全校验 → 同 flowCode 旧版本按占用情况置失效/未发布 → 自身置已发布。
/// </summary>
public sealed record PublishFlowDefinitionCommand(long Id, PublishFlowDefinitionBo Body) : ICommand<bool>;

/// <summary>发布 Handler（移植源 DefServiceImpl.publish + MudAdmin 办理人前置校验）</summary>
public sealed class PublishFlowDefinitionCommandHandler(
    IFlowDefinitionRepository repository,
    IWorkflowDefinitionSemanticValidator semanticValidator,
    IFlowFormRepository forms,
    WorkflowFormPublishService formPublisher,
    ICurrentUser currentUser,
    WorkflowTimerStartService timerStart)
    : ICommandHandler<PublishFlowDefinitionCommand, bool>
{
    public async ValueTask<bool> Handle(PublishFlowDefinitionCommand command, CancellationToken cancellationToken)
    {
        var expectedRevision = FlowDefinitionRevision.Require(command.Body.ExpectedRevision);
        var initial = await repository.GetAsync(command.Id, cancellationToken)
                       ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);

        // 先锁同编码版本族，再按主键重读；避免两个版本并发发布或版本号校验期间状态漂移
        await repository.LockFlowCodeAsync(initial.FlowCode, cancellationToken);
        var definition = await repository.GetForUpdateAsync(command.Id, cancellationToken)
                         ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);
        FlowDefinitionRevision.Ensure(definition, expectedRevision);
        definition.EnsureEditable();
        if (definition.IsPublish != WorkflowPublishStatus.Unpublished)
        {
            throw new DomainException("仅未发布的流程定义可以发布，已发布或已失效定义请复制为新版本");
        }

        var nodes = await repository.GetNodesAsync(command.Id, cancellationToken);
        if (nodes.Count == 0)
        {
            throw new DomainException(WorkflowMessages.NotDrawFlow);
        }

        var skips = await repository.GetSkipsAsync(command.Id, cancellationToken);
        var applyNodeCode = FlowDefinitionRules.ResolveApplyNodeCode(nodes, skips);
        var missing = FlowDefinitionRules.FindNodesMissingAssignee(nodes, applyNodeCode);
        if (missing.Count > 0)
        {
            throw new DomainException($"节点【{string.Join("、", missing)}】未配置办理人!");
        }

        // 经典画布已移除：发布同样过结构校验（模型归一/拒绝），避免历史 CLASSICS 定义被原样发布回写
        FlowDefinitionRules.Structure(definition, nodes, skips);
        FlowDefinitionRules.EnsureSerialGatewaysHaveDefaultBranch(nodes, skips);
        WorkflowNodeTimeout.EnsureNodesValid(nodes);
        WorkflowFormBinding.EnsureDefinitionOnlineForm(nodes, skips);
        await semanticValidator.EnsureValidAsync(nodes, skips, cancellationToken);

        var applyNode = nodes.First(item => item.NodeCode == applyNodeCode);
        var binding = WorkflowFormBinding.ResolveForStart(applyNode);
        if (binding.IsOnline && binding.FormId is { } formId && binding.FormVersionId is { } formVersionId)
        {
            var form = await forms.GetAsync(formId, cancellationToken)
                       ?? throw new DomainException("流程绑定的表单不存在");
            var version = await forms.GetVersionAsync(formVersionId, cancellationToken)
                          ?? throw new DomainException("流程绑定的精确表单版本不存在");
            if (version.FormId != form.Id || form.FormType != FlowForm.TypeInternal)
            {
                throw new DomainException("流程绑定的在线表单版本无效");
            }
            if (version.IsDraft())
            {
                SaveDesignerDefinitionCommandHandler.RequirePermission(currentUser, "workflow:form:publish");
                await formPublisher.PublishAsync(formId, formVersionId, command.Body.ExpectedFormContentHash,
                    cancellationToken);
            }
            else if (version.IsPublish is not (FlowFormVersionRecord.Published or FlowFormVersionRecord.Invalid))
            {
                throw new DomainException("流程绑定的表单版本状态无效");
            }
        }

        // 同编码的其他已发布版本：被实例使用过 → 已失效(9)；未使用 → 回退未发布(0)
        var siblings = await repository.GetByFlowCodeAsync(definition.FlowCode, cancellationToken);
        var otherIds = siblings
            .Where(item => item.Id != definition.Id && item.IsPublish == WorkflowPublishStatus.Published)
            .Select(item => item.Id)
            .ToArray();
        if (otherIds.Length > 0)
        {
            var usedIds = (await repository.GetUsedDefinitionIdsAsync(otherIds, cancellationToken)).ToHashSet();
            var expired = otherIds.Where(usedIds.Contains).ToArray();
            var unused = otherIds.Where(id => !usedIds.Contains(id)).ToArray();
            await repository.UpdatePublishStatusAsync(expired, WorkflowPublishStatus.Expired, cancellationToken);
            await repository.UpdatePublishStatusAsync(unused, WorkflowPublishStatus.Unpublished, cancellationToken);

            // 旧版本不再作为发布版本，启动事件等待行同步取消，避免同编码多版本同时被定时/消息拉起
            foreach (var id in otherIds)
            {
                await timerStart.CancelAsync(id, cancellationToken);
            }
        }

        definition.IsPublish = WorkflowPublishStatus.Published;
        await repository.UpdateAsync(definition, cancellationToken);

        // 开始节点配置了定时/消息启动事件时重建等待行（无配置则只做取消）
        await timerStart.SyncAsync(definition, nodes, cancellationToken);
        return true;
    }
}

/// <summary>取消发布（已被实例使用时禁止）</summary>
public sealed record UnPublishFlowDefinitionCommand(long Id, string? ExpectedRevision) : ICommand<bool>;

/// <summary>取消发布 Handler（已产生实例则禁止）</summary>
public sealed class UnPublishFlowDefinitionCommandHandler(
    IFlowDefinitionRepository repository,
    WorkflowTimerStartService timerStart)
    : ICommandHandler<UnPublishFlowDefinitionCommand, bool>
{
    public async ValueTask<bool> Handle(UnPublishFlowDefinitionCommand command, CancellationToken cancellationToken)
    {
        var expectedRevision = FlowDefinitionRevision.Require(command.ExpectedRevision);
        var definition = await repository.GetForUpdateAsync(command.Id, cancellationToken)
                         ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);
        FlowDefinitionRevision.Ensure(definition, expectedRevision);
        if (definition.IsPublish != WorkflowPublishStatus.Published)
        {
            throw new DomainException("仅已发布的流程定义可以取消发布");
        }

        if (await repository.HasInstanceAsync(definition.Id, cancellationToken))
        {
            throw new DomainException(WorkflowMessages.ExistStartTask);
        }

        definition.IsPublish = WorkflowPublishStatus.Unpublished;
        await repository.UpdateAsync(definition, cancellationToken);
        await timerStart.CancelAsync(definition.Id, cancellationToken);
        return true;
    }
}

/// <summary>复制流程定义</summary>
public sealed record CopyFlowDefinitionCommand(long Id) : ICommand<bool>;

/// <summary>复制 Handler（定义复制升版本，节点/跳转整体复制到新定义）</summary>
public sealed class CopyFlowDefinitionCommandHandler(
    IFlowDefinitionRepository repository,
    IResourceGrantService grants)
    : ICommandHandler<CopyFlowDefinitionCommand, bool>
{
    public async ValueTask<bool> Handle(CopyFlowDefinitionCommand command, CancellationToken cancellationToken)
    {
        // 锁住源定义行，避免复制过程中源定义被并发删除。
        var source = await repository.GetForUpdateAsync(command.Id, cancellationToken)
                     ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);
        var copied = await FlowDefinitionVersionCopy.CopyAsync(repository, source, cancellationToken);
        await grants.CopyAsync(WorkflowResourceAccess.DefinitionType, source.Id, copied.Id, cancellationToken);
        return true;
    }
}

/// <summary>激活/挂起流程定义</summary>
public sealed record ActivateFlowDefinitionCommand(long Id, bool Active) : ICommand<bool>;

/// <summary>激活/挂起 Handler（状态重复时拒绝）</summary>
public sealed class ActivateFlowDefinitionCommandHandler(
    IFlowDefinitionRepository repository,
    WorkflowTimerStartService timerStart)
    : ICommandHandler<ActivateFlowDefinitionCommand, bool>
{
    public async ValueTask<bool> Handle(ActivateFlowDefinitionCommand command, CancellationToken cancellationToken)
    {
        var definition = await repository.GetForUpdateAsync(command.Id, cancellationToken)
                         ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);

        if (command.Active)
        {
            if (definition.ActivityStatus == WorkflowActivityStatus.Active)
            {
                throw new DomainException(WorkflowMessages.DefinitionAlreadyActive);
            }
            definition.ActivityStatus = WorkflowActivityStatus.Active;
        }
        else
        {
            if (definition.ActivityStatus == WorkflowActivityStatus.Suspended)
            {
                throw new DomainException(WorkflowMessages.DefinitionAlreadySuspended);
            }
            definition.ActivityStatus = WorkflowActivityStatus.Suspended;
        }

        var updated = await repository.UpdateAsync(definition, cancellationToken);

        // 挂起 → 取消启动事件等待行；激活 → 按开始节点配置重建（仅已发布定义会产生等待行）
        if (command.Active)
        {
            var nodes = await repository.GetNodesAsync(definition.Id, cancellationToken);
            await timerStart.SyncAsync(definition, nodes, cancellationToken);
        }
        else
        {
            await timerStart.CancelAsync(definition.Id, cancellationToken);
        }
        return updated;
    }
}
