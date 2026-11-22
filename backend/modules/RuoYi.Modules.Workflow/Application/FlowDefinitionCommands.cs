using RuoYi.Api.Contracts.Commands;
using RuoYi.Modules.Workflow.Application.Ports;
using RuoYi.Modules.Workflow.Domain;
using RuoYi.Modules.Workflow.Dtos;

namespace RuoYi.Modules.Workflow.Application;

/// <summary>
/// 新增流程定义（对应源 POST /workflow/definition → defService.checkAndSave：保存定义主表并按 flowCode 生成版本）。
/// 与源端差异：本端同时写入 MIMIC 骨架节点/跳转，保证定义创建后即可用设计器打开。
/// </summary>
public sealed record AddFlowDefinitionCommand(FlowDefinitionBo Body) : ICommand<long>, ITransactionalCommand;

/// <summary>修改流程定义（对应源 PUT /workflow/definition → defService.updateById：非空字段更新）</summary>
public sealed record UpdateFlowDefinitionCommand(FlowDefinitionBo Body) : ICommand<bool>, ITransactionalCommand;

/// <summary>
/// 发布流程定义（对应源 PUT /workflow/definition/publish/{id}）：
/// 办理人齐全校验 → 同 flowCode 旧版本按占用情况置失效/未发布 → 自身置已发布。
/// </summary>
public sealed record PublishFlowDefinitionCommand(long Id) : ICommand<bool>, ITransactionalCommand;

/// <summary>取消发布（对应源 PUT /workflow/definition/unPublish/{id}；已被实例使用时禁止）</summary>
public sealed record UnPublishFlowDefinitionCommand(long Id) : ICommand<bool>, ITransactionalCommand;

/// <summary>批量删除流程定义（对应源 DELETE /workflow/definition/{ids}）</summary>
public sealed record DeleteFlowDefinitionCommand(long[] Ids) : ICommand<bool>, ITransactionalCommand;

/// <summary>复制流程定义（对应源 POST /workflow/definition/copy/{id}：定义 + 节点 + 跳转整体复制并升版本）</summary>
public sealed record CopyFlowDefinitionCommand(long Id) : ICommand<bool>, ITransactionalCommand;

/// <summary>激活/挂起流程定义（对应源 PUT /workflow/definition/active/{id}?active=）</summary>
public sealed record ActivateFlowDefinitionCommand(long Id, bool Active) : ICommand<bool>, ITransactionalCommand;

/// <summary>导入流程定义 JSON（对应源 POST /workflow/definition/importDef：解析 → 结构校验 → 落定义/节点/跳转）</summary>
public sealed record ImportFlowDefinitionCommand(string Json, string? Category) : ICommand<bool>, ITransactionalCommand;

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

        var siblings = await repository.GetByFlowCodeAsync(body.FlowCode.Trim(), cancellationToken);
        var definition = new FlowDefinition
        {
            FlowCode = body.FlowCode.Trim(),
            FlowName = body.FlowName ?? string.Empty,
            // 设计器模型只有 MIMIC 一种；非 MIMIC 入参由 FlowDefinitionBoValidator 显式拒绝
            ModelValue = WorkflowConstants.DesignerModelMimic,
            Category = body.Category,
            Version = FlowDefinitionRules.NextVersion(siblings.Select(d => ((string?)d.Version, d.CreateTime))),
            IsPublish = WorkflowPublishStatus.Unpublished,
            FormCustom = body.FormCustom,
            FormPath = body.FormPath,
            ListenerType = body.ListenerType,
            ListenerPath = body.ListenerPath,
            Ext = body.Ext,
            DefConfig = body.DefConfig
        };

        await repository.AddAsync(definition, cancellationToken);

        // 同步落 MIMIC 骨架（开始 → 发起人 → 结束）：设计器/预览只认节点数据，
        // 仅有定义主表时 query-def 返回空 nodeList，前端会把该定义降级成空白草稿甚至保存成新版本。
        var (nodes, skips) = FlowSkeleton.Build(definition.Id);
        FlowDefinitionRules.Structure(definition, nodes, skips);
        await repository.AddNodesAsync(nodes, cancellationToken);
        await repository.AddSkipsAsync(skips, cancellationToken);
        return definition.Id;
    }
}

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

        var definition = await repository.GetAsync(id, cancellationToken)
                         ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);

        if (!string.IsNullOrWhiteSpace(body.FlowCode))
        {
            definition.FlowCode = body.FlowCode.Trim();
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
        if (body.FormCustom is not null)
        {
            definition.FormCustom = body.FormCustom;
        }
        if (body.FormPath is not null)
        {
            definition.FormPath = body.FormPath;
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
        if (body.DefConfig is not null)
        {
            definition.DefConfig = body.DefConfig;
        }

        return await repository.UpdateAsync(definition, cancellationToken);
    }
}

/// <summary>发布 Handler（移植源 DefServiceImpl.publish + RuoYi 办理人前置校验）</summary>
public sealed class PublishFlowDefinitionCommandHandler(
    IFlowDefinitionRepository repository,
    WorkflowTimerStartService timerStart)
    : ICommandHandler<PublishFlowDefinitionCommand, bool>
{
    public async ValueTask<bool> Handle(PublishFlowDefinitionCommand command, CancellationToken cancellationToken)
    {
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

        var definition = await repository.GetAsync(command.Id, cancellationToken)
                         ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);

        // 经典画布已移除：发布同样过结构校验（模型归一/拒绝），避免历史 CLASSICS 定义被原样发布回写
        FlowDefinitionRules.Structure(definition, nodes, skips);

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

/// <summary>取消发布 Handler（对应源 unPublish：已产生实例则禁止）</summary>
public sealed class UnPublishFlowDefinitionCommandHandler(
    IFlowDefinitionRepository repository,
    WorkflowTimerStartService timerStart)
    : ICommandHandler<UnPublishFlowDefinitionCommand, bool>
{
    public async ValueTask<bool> Handle(UnPublishFlowDefinitionCommand command, CancellationToken cancellationToken)
    {
        var definition = await repository.GetAsync(command.Id, cancellationToken)
                         ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);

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

/// <summary>
/// 删除 Handler（移植源 FlwDefinitionServiceImpl.removeDef + DefServiceImpl.removeDef）：
/// 历史任务占用 → 提示已被使用；产生过实例 → 不可操作；否则级联逻辑删除节点/跳转/定义。
/// </summary>
public sealed class DeleteFlowDefinitionCommandHandler(
    IFlowDefinitionRepository repository,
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

        await repository.DeleteAsync(ids, cancellationToken);
        return true;
    }
}

/// <summary>复制 Handler（对应源 copyDef：定义复制升版本，节点/跳转整体复制到新定义）</summary>
public sealed class CopyFlowDefinitionCommandHandler(IFlowDefinitionRepository repository)
    : ICommandHandler<CopyFlowDefinitionCommand, bool>
{
    public async ValueTask<bool> Handle(CopyFlowDefinitionCommand command, CancellationToken cancellationToken)
    {
        var source = await repository.GetAsync(command.Id, cancellationToken)
                     ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);

        var siblings = await repository.GetByFlowCodeAsync(source.FlowCode, cancellationToken);
        var definition = new FlowDefinition
        {
            FlowCode = source.FlowCode,
            FlowName = source.FlowName,
            // 历史数据可能是经典画布：复制出的新版本统一按 MIMIC 落库
            ModelValue = WorkflowConstants.DesignerModelMimic,
            Category = source.Category,
            Version = FlowDefinitionRules.NextVersion(siblings.Select(item => ((string?)item.Version, item.CreateTime))),
            IsPublish = WorkflowPublishStatus.Unpublished,
            FormCustom = source.FormCustom,
            FormPath = source.FormPath,
            ActivityStatus = source.ActivityStatus,
            ListenerType = source.ListenerType,
            ListenerPath = source.ListenerPath,
            Ext = source.Ext,
            DefConfig = source.DefConfig
        };
        var nodes = (await repository.GetNodesAsync(source.Id, cancellationToken)).Select(node => new FlowNode
        {
            NodeType = node.NodeType,
            NodeCode = node.NodeCode,
            NodeName = node.NodeName,
            PermissionFlag = node.PermissionFlag,
            NodeRatio = node.NodeRatio,
            Coordinate = node.Coordinate,
            AnyNodeSkip = node.AnyNodeSkip,
            ListenerType = node.ListenerType,
            ListenerPath = node.ListenerPath,
            FormCustom = node.FormCustom,
            FormPath = node.FormPath,
            Ext = node.Ext,
            EventType = node.EventType,
            EventName = node.EventName,
            AttachedToNodeCode = node.AttachedToNodeCode,
            Interrupting = node.Interrupting
        }).ToList();

        var skips = (await repository.GetSkipsAsync(source.Id, cancellationToken)).Select(skip => new FlowSkip
        {
            NowNodeCode = skip.NowNodeCode,
            NowNodeType = skip.NowNodeType,
            NextNodeCode = skip.NextNodeCode,
            NextNodeType = skip.NextNodeType,
            SkipName = skip.SkipName,
            SkipType = skip.SkipType,
            SkipCondition = skip.SkipCondition,
            Coordinate = skip.Coordinate
        }).ToList();

        // 经典画布已移除：复制出的新版本按 MIMIC 落库，落库前先过结构校验，
        // 历史 CLASSICS 的任意拓扑不满足约束时直接拒绝，避免复制出前端打不开的定义
        FlowDefinitionRules.Structure(definition, nodes, skips);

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

/// <summary>激活/挂起 Handler（对应源 active/unActive：状态重复时拒绝）</summary>
public sealed class ActivateFlowDefinitionCommandHandler(
    IFlowDefinitionRepository repository,
    WorkflowTimerStartService timerStart)
    : ICommandHandler<ActivateFlowDefinitionCommand, bool>
{
    public async ValueTask<bool> Handle(ActivateFlowDefinitionCommand command, CancellationToken cancellationToken)
    {
        var definition = await repository.GetAsync(command.Id, cancellationToken)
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

/// <summary>导入 Handler（移植源 importJson → importDef：结构校验通过后一次性落定义/节点/跳转）</summary>
public sealed class ImportFlowDefinitionCommandHandler(IFlowDefinitionRepository repository)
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
