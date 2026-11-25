using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.Workflow.Application.Ports;
using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.Modules.Workflow.Dtos;

namespace MudAdmin.Modules.Workflow.Application;

/// <summary>新增委托代理（同一委托人时间窗不可重叠）</summary>
public sealed record AddFlowDelegateCommand(FlowDelegateBo Body) : ICommand<long>, ITransactionalCommand;

/// <summary>修改委托代理（重置时间窗时重新校验重叠）</summary>
public sealed record UpdateFlowDelegateCommand(FlowDelegateBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>批量删除委托代理（逻辑删除）</summary>
public sealed record DeleteFlowDelegateCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>新增委托代理 Handler</summary>
public sealed class AddFlowDelegateCommandHandler(IFlowDelegateRepository repository)
    : ICommandHandler<AddFlowDelegateCommand, long>
{
    public async ValueTask<long> Handle(AddFlowDelegateCommand command, CancellationToken cancellationToken)
    {
        var entity = new FlowDelegation();
        await ApplyAsync(entity, command.Body, repository, isNew: true, cancellationToken);
        await repository.AddAsync(entity, cancellationToken);
        return entity.Id;
    }

    /// <summary>写入并校验时间窗/范围/人员（新增/修改共用）</summary>
    internal static async Task ApplyAsync(FlowDelegation entity, FlowDelegateBo body, IFlowDelegateRepository repository,
        bool isNew, CancellationToken ct)
    {
        entity.DelegatorId = body.DelegatorId ?? entity.DelegatorId;
        entity.DelegateId = body.DelegateId ?? entity.DelegateId;
        entity.ScopeType = WorkflowDelegateScope.Normalize(body.ScopeType ?? entity.ScopeType);
        entity.ScopeId = body.ScopeId ?? entity.ScopeId;
        entity.StartAt = body.StartAt ?? entity.StartAt;
        entity.EndAt = body.EndAt ?? entity.EndAt;
        entity.Enabled = body.Enabled ?? (isNew ? 1 : entity.Enabled);
        entity.Remark = body.Remark;
        FlowDelegateRules.EnsureValid(entity);

        if (entity.ScopeType == WorkflowDelegateScope.Category
            && !await repository.CategoryExistsAsync(entity.ScopeId!.Value, ct))
        {
            throw new ServiceException("委托的流程分类不存在");
        }
        if (entity.ScopeType == WorkflowDelegateScope.Definition
            && !await repository.DefinitionExistsAsync(entity.ScopeId!.Value, ct))
        {
            throw new ServiceException("委托的流程定义不存在");
        }
        if (entity.Enabled == 1
            && await repository.OverlapsAsync(entity.DelegatorId, entity.StartAt, entity.EndAt,
                entity.Id == 0 ? null : entity.Id, ct))
        {
            throw new ServiceException("该委托人在所选时间段内已有生效的委托，请调整时间或先停用原委托");
        }
    }
}

/// <summary>修改委托代理 Handler</summary>
public sealed class UpdateFlowDelegateCommandHandler(IFlowDelegateRepository repository)
    : ICommandHandler<UpdateFlowDelegateCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateFlowDelegateCommand command,
        CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.Id is not { } id)
        {
            throw new ServiceException("主键不能为空");
        }
        var entity = await repository.GetAsync(id, cancellationToken)
                     ?? throw new ServiceException("委托代理不存在或已删除");
        await AddFlowDelegateCommandHandler.ApplyAsync(entity, body, repository, isNew: false, cancellationToken);
        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ServiceException("委托代理不存在或已删除");
        }
        return null;
    }
}

/// <summary>删除委托代理 Handler</summary>
public sealed class DeleteFlowDelegateCommandHandler(IFlowDelegateRepository repository)
    : ICommandHandler<DeleteFlowDelegateCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteFlowDelegateCommand command,
        CancellationToken cancellationToken)
    {
        if (command.Ids.Length > 0)
        {
            await repository.DeleteAsync(command.Ids, cancellationToken);
        }
        return null;
    }
}
