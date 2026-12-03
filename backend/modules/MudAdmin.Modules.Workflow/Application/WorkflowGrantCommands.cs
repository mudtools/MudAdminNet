using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Security.ResourceAuthorization;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>全量替换流程定义的发起授权（直接配置，不含继承）。</summary>
public sealed record SaveFlowDefinitionGrantsCommand(long DefinitionId, SaveResourceGrantsBo Body)
    : ICommand<long>, ITransactionalCommand;

/// <summary>全量替换流程分类的发起授权。</summary>
public sealed record SaveFlowCategoryGrantsCommand(long CategoryId, SaveResourceGrantsBo Body)
    : ICommand<long>, ITransactionalCommand;

public sealed class SaveFlowDefinitionGrantsCommandHandler(
    IResourceGrantService grants,
    IFlowDefinitionRepository definitions)
    : ICommandHandler<SaveFlowDefinitionGrantsCommand, long>
{
    public async ValueTask<long> Handle(SaveFlowDefinitionGrantsCommand command, CancellationToken cancellationToken)
    {
        // 锁定义行后再校验存在性，避免与删除交错。
        if (await definitions.GetForUpdateAsync(command.DefinitionId, cancellationToken) is null)
        {
            throw new DomainException("流程定义不存在或已删除");
        }
        var items = command.Body.Items
            .Select(a => new ResourceGrantItem(a.SubjectType, a.SubjectId, a.Actions))
            .ToArray();
        await grants.ReplaceAsync(WorkflowResourceAccess.DefinitionType, command.DefinitionId, items,
            cancellationToken);
        return command.DefinitionId;
    }
}

public sealed class SaveFlowCategoryGrantsCommandHandler(
    IResourceGrantService grants,
    IFlowCategoryRepository categories)
    : ICommandHandler<SaveFlowCategoryGrantsCommand, long>
{
    public async ValueTask<long> Handle(SaveFlowCategoryGrantsCommand command, CancellationToken cancellationToken)
    {
        if (await categories.GetAsync(command.CategoryId, cancellationToken) is null)
        {
            throw new DomainException("流程分类不存在或已删除");
        }
        var items = command.Body.Items
            .Select(a => new ResourceGrantItem(a.SubjectType, a.SubjectId, a.Actions))
            .ToArray();
        await grants.ReplaceAsync(WorkflowResourceAccess.CategoryType, command.CategoryId, items,
            cancellationToken);
        return command.CategoryId;
    }
}
