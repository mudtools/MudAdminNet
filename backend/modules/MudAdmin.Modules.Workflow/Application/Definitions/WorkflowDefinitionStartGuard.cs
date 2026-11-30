using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Definitions;

/// <summary>发起事务内锁定定义并校验发布态与设计修订号。</summary>
public sealed class WorkflowDefinitionStartGuard(IFlowDefinitionRepository definitions)
{
    public async Task<FlowDefinition> EnsureAsync(long definitionId, string? expectedRevision,
        CancellationToken ct)
    {
        var definition = await definitions.GetForUpdateAsync(definitionId, ct)
                         ?? throw new DomainException(WorkflowMessages.DefinitionNotFound);
        if (!string.IsNullOrWhiteSpace(expectedRevision))
        {
            FlowDefinitionRevision.Ensure(definition, FlowDefinitionRevision.Require(expectedRevision));
        }
        if (definition.IsPublish != WorkflowPublishStatus.Published
            || definition.ActivityStatus != WorkflowActivityStatus.Active)
        {
            throw new DomainException("流程定义未发布或已挂起，不能发起");
        }
        return definition;
    }

    public async Task<FlowDefinition> EnsureVersionAsync(string flowCode, string version,
        CancellationToken ct)
    {
        await definitions.LockFlowCodeAsync(flowCode, ct);
        var selected = (await definitions.GetByFlowCodeAsync(flowCode, ct))
            .FirstOrDefault(definition => definition.IsPublish == WorkflowPublishStatus.Published
                                          && string.Equals(definition.Version, version, StringComparison.Ordinal));
        return selected is null
            ? throw new DomainException($"流程【{flowCode}】版本 [{version}] 未发布或已挂起")
            : await EnsureAsync(selected.Id, null, ct);
    }

    public async Task<FlowDefinition> EnsureByFlowCodeAsync(string flowCode, string? expectedRevision,
        CancellationToken ct)
    {
        await definitions.LockFlowCodeAsync(flowCode, ct);
        var published = (await definitions.GetByFlowCodeAsync(flowCode, ct))
            .Where(definition => definition.IsPublish == WorkflowPublishStatus.Published)
            .OrderByDescending(definition => definition.Id)
            .FirstOrDefault()
            ?? throw new DomainException($"流程【{flowCode}】未发布，无法发起");
        return await EnsureAsync(published.Id, expectedRevision, ct);
    }
}
