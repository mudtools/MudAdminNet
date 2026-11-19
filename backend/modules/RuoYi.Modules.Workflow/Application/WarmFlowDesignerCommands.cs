using RuoYi.Api.Contracts.Commands;
using RuoYi.Modules.Workflow.Application.Ports;
using RuoYi.Modules.Workflow.Domain;
using RuoYi.Modules.Workflow.Dtos;

namespace RuoYi.Modules.Workflow.Application;

/// <summary>
/// 设计器保存流程定义（对应源 POST /warm-flow/save-json → DefServiceImpl.saveDef）：
/// 结构校验 → 新增时生成版本；已存在时（非 onlyNodeSkip）更新定义并整体替换节点/跳转。
/// </summary>
public sealed record SaveWarmFlowDefinitionCommand(DefJson Definition, bool OnlyNodeSkip)
    : ICommand<object?>, ITransactionalCommand;

/// <summary>设计器保存 Handler（移植源 DefServiceImpl.saveDef / checkFlowLegal）</summary>
public sealed class SaveWarmFlowDefinitionCommandHandler(IFlowDefinitionRepository repository)
    : ICommandHandler<SaveWarmFlowDefinitionCommand, object?>
{
    public async ValueTask<object?> Handle(SaveWarmFlowDefinitionCommand command, CancellationToken ct)
    {
        var (definition, nodes, skips) = FlowDefinitionJson.ToEntities(command.Definition);
        var isNew = definition.Id == 0;

        if (isNew)
        {
            var siblings = await repository.GetByFlowCodeAsync(definition.FlowCode, ct);
            definition.Version = FlowDefinitionRules.NextVersion(
                siblings.Select(item => ((string?)item.Version, item.CreateTime)));
            definition.IsPublish = WorkflowPublishStatus.UNPUBLISHED;
        }
        else
        {
            // 更新场景（源 MyBatis-Plus 非空更新语义）：版本/发布态/激活态/引擎配置不由设计器覆盖
            var existing = await repository.GetAsync(definition.Id, ct)
                           ?? throw new DomainException(WorkflowMessages.DEFINITION_NOT_FOUND);

            // 引擎办理时读活定义的节点/跳转：已产生实例的版本若被原地改写，运行中流程的路径会随之变化，
            // 因此禁止原地编辑，要求复制为新版本（CopyFlowDefinitionCommand）。
            if (await repository.HasInstanceAsync(definition.Id, ct))
            {
                throw new DomainException(WorkflowMessages.DEFINITION_IN_USE);
            }

            definition.Version = existing.Version;
            definition.IsPublish = existing.IsPublish;
            definition.ActivityStatus = existing.ActivityStatus;
            if (string.IsNullOrWhiteSpace(definition.DefConfig))
            {
                definition.DefConfig = existing.DefConfig;
            }
        }

        // 结构校验先于任何写操作（源 checkFlowLegal）
        FlowDefinitionRules.Structure(definition, nodes, skips);

        if (isNew)
        {
            await repository.AddAsync(definition, ct);
        }
        else
        {
            if (!command.OnlyNodeSkip && !await repository.UpdateAsync(definition, ct))
            {
                throw new DomainException(WorkflowMessages.DEFINITION_NOT_FOUND);
            }
            await repository.DeleteNodesAsync(definition.Id, ct);
            await repository.DeleteSkipsAsync(definition.Id, ct);
        }

        foreach (var node in nodes)
        {
            node.DefinitionId = definition.Id;
            if (string.IsNullOrWhiteSpace(node.NodeRatio))
            {
                node.NodeRatio = "0";
            }
        }
        foreach (var skip in skips)
        {
            skip.DefinitionId = definition.Id;
        }

        await repository.AddNodesAsync(nodes, ct);
        await repository.AddSkipsAsync(skips, ct);
        return null;
    }
}
