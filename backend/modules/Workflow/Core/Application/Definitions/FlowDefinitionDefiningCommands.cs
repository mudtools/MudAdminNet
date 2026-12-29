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
/// 新增流程定义。
/// 与源端差异：本端同时写入 MIMIC 骨架节点/跳转，保证定义创建后即可用设计器打开。
/// </summary>
public sealed record AddFlowDefinitionCommand(FlowDefinitionBo Body) : ICommand<long>;

/// <summary>新增 Handler：flowCode 必填 → 按同编码历史版本生成新版本 → 落定义与骨架节点</summary>
public sealed class AddFlowDefinitionCommandHandler(IFlowDefinitionRepository repository)
    : ICommandHandler<AddFlowDefinitionCommand, long>
{
    public async ValueTask<long> Handle(AddFlowDefinitionCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (string.IsNullOrWhiteSpace(body.FlowCode))
        {
            throw new DomainException("流程编码不能为空!");
        }

        var flowCode = body.FlowCode.Trim();
        await repository.LockFlowCodeAsync(flowCode, cancellationToken);
        var siblings = await repository.GetByFlowCodeAsync(flowCode, cancellationToken);
        var definition = new FlowDefinition
        {
            FlowCode = flowCode,
            FlowName = body.FlowName ?? string.Empty,
            // 设计器模型只有 MIMIC 一种；非 MIMIC 入参由 FlowDefinitionBoValidator 显式拒绝
            ModelValue = WorkflowConstants.DesignerModelMimic,
            Category = body.Category,
            Version = FlowDefinitionRules.NextVersion(siblings.Select(d => ((string?)d.Version, d.CreateTime))),
            IsPublish = WorkflowPublishStatus.Unpublished,
            DesignRevision = 0,
            ListenerType = body.ListenerType,
            ListenerPath = body.ListenerPath,
            Ext = body.Ext
        };

        await repository.AddAsync(definition, cancellationToken);

        // 同步落 MIMIC 骨架（开始 → 发起人 → 结束）：设计器/预览只认节点数据，
        // 仅有定义主表时 query-def 返回空 nodeList，前端会把该定义降级成空白草稿甚至保存成新版本。
        var (nodes, skips) = FlowSkeleton.Build(definition.Id);
        FlowDefinitionRules.Structure(definition, nodes, skips);
        WorkflowNodeTimeout.EnsureNodesValid(nodes);
        FlowDefinitionBinding.ApplyDefaultBinding(nodes, skips,
            body.FormBinding is null ? null : WorkflowFormBindingMapper.Parse(body.FormBinding));
        await repository.AddNodesAsync(nodes, cancellationToken);
        await repository.AddSkipsAsync(skips, cancellationToken);
        return definition.Id;
    }
}

/// <summary>修改流程定义</summary>
public sealed record UpdateFlowDefinitionCommand(FlowDefinitionBo Body) : ICommand<bool>;

/// <summary>修改 Handler：加载定义 → 合并非空字段（等价 MyBatis-Plus 非空更新）→ 保存</summary>
public sealed class UpdateFlowDefinitionCommandHandler(IFlowDefinitionRepository repository)
    : ICommandHandler<UpdateFlowDefinitionCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateFlowDefinitionCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.Id is not { } id)
        {
            throw new ServiceException("流程定义id不能为空!");
        }

        var expectedRevision = FlowDefinitionRevision.Require(body.ExpectedRevision);
        var definition = await repository.GetForUpdateAsync(id, cancellationToken)
                         ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);
        FlowDefinitionRevision.Ensure(definition, expectedRevision);
        definition.EnsureEditable();
        var formBinding = body.FormBinding is null ? (WorkflowFormBinding?)null : WorkflowFormBindingMapper.Parse(body.FormBinding);

        // 流程编码是版本族身份（历史版本、发布锁、设计器锁均按编码）：编辑只允许回显，不允许改写
        if (!string.IsNullOrWhiteSpace(body.FlowCode)
            && !string.Equals(body.FlowCode.Trim(), definition.FlowCode, StringComparison.Ordinal))
        {
            throw new DomainException(WorkflowMessages.FlowCodeImmutable);
        }
        if (!string.IsNullOrWhiteSpace(body.FlowName))
        {
            definition.FlowName = body.FlowName;
        }
        // 经典画布已移除：无论入参是否携带模型值，一律归一为 MIMIC（校验器已拒绝其它值）
        definition.ModelValue = WorkflowConstants.DesignerModelMimic;
        if (body.Category is not null)
        {
            definition.Category = body.Category;
        }
        if (body.ListenerType is not null)
        {
            definition.ListenerType = body.ListenerType;
        }
        if (body.ListenerPath is not null)
        {
            definition.ListenerPath = body.ListenerPath;
        }
        if (body.Ext is not null)
        {
            definition.Ext = body.Ext;
        }
        var updated = await repository.UpdateAsync(definition, cancellationToken);
        if (formBinding is not null)
        {
            var nodes = await repository.GetNodesAsync(definition.Id, cancellationToken);
            var skips = await repository.GetSkipsAsync(definition.Id, cancellationToken);
            if (FlowDefinitionBinding.ApplyDefaultBinding(nodes, skips, formBinding) is { } applyNode)
            {
                await repository.UpdateNodeFormBindingAsync([applyNode], cancellationToken);
            }
        }
        return updated;
    }
}

/// <summary>批量删除流程定义</summary>
public sealed record DeleteFlowDefinitionCommand(long[] Ids) : ICommand<bool>;

/// <summary>
/// 删除 Handler（移植源 FlwDefinitionServiceImpl.removeDef + DefServiceImpl.removeDef）：
/// 历史任务占用 → 提示已被使用；产生过实例 → 不可操作；否则级联逻辑删除节点/跳转/定义。
/// </summary>
public sealed class DeleteFlowDefinitionCommandHandler(
    IFlowDefinitionRepository repository,
    IResourceGrantService grants,
    WorkflowTimerStartService timerStart)
    : ICommandHandler<DeleteFlowDefinitionCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteFlowDefinitionCommand command, CancellationToken cancellationToken)
    {
        var ids = command.Ids.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return false;
        }

        var historyUsed = await repository.GetHistoryUsedDefinitionIdsAsync(ids, cancellationToken);
        if (historyUsed.Count > 0)
        {
            var definitions = await repository.GetByIdsAsync(historyUsed, cancellationToken);
            throw new DomainException($"流程定义【{string.Join(",", definitions.Select(item => item.FlowCode))}】已被使用不可被删除！");
        }

        foreach (var id in ids)
        {
            if (await repository.HasInstanceAsync(id, cancellationToken))
            {
                throw new DomainException(WorkflowMessages.ExistStartTask);
            }
        }

        foreach (var id in ids)
        {
            await repository.DeleteNodesAsync(id, cancellationToken);
            await repository.DeleteSkipsAsync(id, cancellationToken);
            await timerStart.CancelAsync(id, cancellationToken);
        }

        await grants.DeleteAsync(WorkflowResourceAccess.DefinitionType, ids, cancellationToken);
        await repository.DeleteAsync(ids, cancellationToken);
        return true;
    }
}

/// <summary>导入流程定义 JSON（解析 → 结构校验 → 落定义/节点/跳转）</summary>
public sealed record ImportFlowDefinitionCommand(string Json, string? Category) : ICommand<bool>;

/// <summary>导入 Handler（移植源 importJson → importDef：结构校验通过后一次性落定义/节点/跳转）</summary>
public sealed class ImportFlowDefinitionCommandHandler(IFlowDefinitionRepository repository,
    IWorkflowDefinitionSemanticValidator semanticValidator,
    WorkflowSubProcessGraphValidator subProcessGraph)
    : ICommandHandler<ImportFlowDefinitionCommand, bool>
{
    public async ValueTask<bool> Handle(ImportFlowDefinitionCommand command, CancellationToken cancellationToken)
    {
        var defJson = FlowDefinitionJson.Deserialize(command.Json);
        if (!string.IsNullOrWhiteSpace(command.Category))
        {
            defJson.Category = command.Category;
        }

        var (definition, nodes, skips) = FlowDefinitionJson.ToEntities(defJson);
        definition.IsPublish = WorkflowPublishStatus.Unpublished;

        var siblings = await repository.GetByFlowCodeAsync(definition.FlowCode, cancellationToken);
        definition.Version = FlowDefinitionRules.NextVersion(
            siblings.Select(item => ((string?)item.Version, item.CreateTime)));

        // 结构校验先于落库（源 structureFlow 语义）：单开始节点、节点编码唯一、跳转合法性等
        FlowDefinitionRules.Structure(definition, nodes, skips);
        WorkflowNodeTimeout.EnsureNodesValid(nodes);
        await subProcessGraph.ValidateAsync(definition, nodes, cancellationToken);
        await semanticValidator.EnsureValidAsync(nodes, skips, cancellationToken);

        await repository.AddAsync(definition, cancellationToken);

        foreach (var node in nodes)
        {
            node.DefinitionId = definition.Id;
        }
        foreach (var skip in skips)
        {
            skip.DefinitionId = definition.Id;
        }

        await repository.AddNodesAsync(nodes, cancellationToken);
        await repository.AddSkipsAsync(skips, cancellationToken);
        return true;
    }
}

/// <summary>定义级绑定写入口：定义表不再存表单列，默认绑定落在开始节点的申请人节点</summary>
internal static class FlowDefinitionBinding
{
    public static FlowNode? ApplyDefaultBinding(IReadOnlyList<FlowNode> nodes, IReadOnlyList<FlowSkip> skips,
        WorkflowFormBinding? formBinding)
    {
        if (formBinding is null)
        {
            return null;
        }
        FlowNode applyNode;
        try
        {
            applyNode = WorkflowPath.ResolveApplyNode(nodes, skips);
        }
        catch (DomainException)
        {
            return null;
        }
        applyNode.FormBinding = formBinding.Value.ToStorageJson();
        return applyNode;
    }
}
