using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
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

/// <summary>委托对象归属：普通用户只能新增、查看和维护自己发出的委托，管理员可跨用户维护。</summary>
internal static class FlowDelegateAccess
{
    internal static long OwnerForAdd(ICurrentUser currentUser, long? requestedDelegatorId)
    {
        if (currentUser.IsAdmin)
        {
            return requestedDelegatorId
                   ?? currentUser.UserId
                   ?? throw new ServiceException("当前用户未登录");
        }

        var userId = currentUser.UserId ?? throw new ServiceException("当前用户未登录");
        if (requestedDelegatorId is { } requested && requested != userId)
        {
            throw new ServiceException("无权为其他用户新增委托代理");
        }
        return userId;
    }

    internal static void EnsureOwned(FlowDelegation entity, ICurrentUser currentUser)
    {
        if (currentUser.IsAdmin)
        {
            return;
        }
        var userId = currentUser.UserId ?? throw new ServiceException("当前用户未登录");
        if (entity.DelegatorId != userId)
        {
            throw new ServiceException("委托代理不存在或已删除");
        }
    }

    internal static void EnsureDelegatorUnchanged(FlowDelegation entity, ICurrentUser currentUser,
        long? requestedDelegatorId)
    {
        if (!currentUser.IsAdmin && requestedDelegatorId is { } requested && requested != entity.DelegatorId)
        {
            throw new ServiceException("委托代理不存在或已删除");
        }
    }

    /// <summary>返回读侧收窄的委托人；管理员返回 null 表示不限制，未登录用户直接拒绝。</summary>
    internal static long? ReadOwner(ICurrentUser currentUser)
        => currentUser.IsAdmin ? null : currentUser.UserId ?? throw new ServiceException("当前用户未登录");
}

/// <summary>新增委托代理 Handler</summary>
public sealed class AddFlowDelegateCommandHandler(
    IFlowDelegateRepository repository,
    ISystemDirectory directory,
    ICurrentUser currentUser)
    : ICommandHandler<AddFlowDelegateCommand, long>
{
    public async ValueTask<long> Handle(AddFlowDelegateCommand command, CancellationToken cancellationToken)
    {
        var entity = new FlowDelegation
        {
            DelegatorId = FlowDelegateAccess.OwnerForAdd(currentUser, command.Body.DelegatorId)
        };
        await ApplyAsync(entity, command.Body, repository, directory, isNew: true,
            originalDelegatorId: null, originalEnabled: null, cancellationToken);
        await repository.AddAsync(entity, cancellationToken);
        return entity.Id;
    }

    /// <summary>在候选对象上应用修改，校验或条件写入失败时不污染已加载对象。</summary>
    internal static FlowDelegation CopyForUpdate(FlowDelegation source) => new()
    {
        Id = source.Id,
        DelegatorId = source.DelegatorId,
        DelegateId = source.DelegateId,
        ScopeType = source.ScopeType,
        ScopeId = source.ScopeId,
        StartAt = source.StartAt,
        EndAt = source.EndAt,
        Enabled = source.Enabled,
        Remark = source.Remark,
        DelFlag = source.DelFlag,
        CreateDept = source.CreateDept,
        CreateBy = source.CreateBy,
        CreateTime = source.CreateTime,
        UpdateBy = source.UpdateBy,
        UpdateTime = source.UpdateTime
    };

    /// <summary>
    /// 写入并校验时间窗/范围/人员（新增/修改共用）。
    /// 修改时同时锁定原委托人和新委托人，避免管理员转移委托人时出现时间窗竞态。
    /// </summary>
    internal static async Task ApplyAsync(FlowDelegation entity, FlowDelegateBo body,
        IFlowDelegateRepository repository, ISystemDirectory directory, bool isNew, long? originalDelegatorId,
        int? originalEnabled, CancellationToken ct)
    {
        if (!isNew && body.DelegatorId is { } requestedDelegatorId)
        {
            entity.DelegatorId = requestedDelegatorId;
        }
        entity.DelegateId = body.DelegateId ?? entity.DelegateId;
        entity.ScopeType = WorkflowDelegateScope.Normalize(body.ScopeType ?? entity.ScopeType);
        entity.ScopeId = body.ScopeId ?? entity.ScopeId;
        entity.StartAt = body.StartAt ?? entity.StartAt;
        entity.EndAt = body.EndAt ?? entity.EndAt;
        entity.Enabled = body.Enabled ?? (isNew ? 1 : entity.Enabled);
        entity.Remark = body.Remark;
        FlowDelegateRules.EnsureValid(entity);

        var enabledUserIds = (await directory.GetEnabledUserIdsAsync(
            [entity.DelegatorId, entity.DelegateId], ct)).ToHashSet();
        if (!enabledUserIds.Contains(entity.DelegatorId))
        {
            throw new ServiceException("委托人不存在或已停用");
        }
        if (!enabledUserIds.Contains(entity.DelegateId))
        {
            throw new ServiceException("代理人不存在或已停用");
        }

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

        var lockIds = new HashSet<long>();
        if (entity.Enabled == 1)
        {
            lockIds.Add(entity.DelegatorId);
        }
        if (!isNew && originalEnabled == 1 && originalDelegatorId is { } previousOwner)
        {
            lockIds.Add(previousOwner);
        }
        foreach (var delegatorId in lockIds.OrderBy(id => id))
        {
            // 先取得数据库层面的委托人互斥锁，再检查时间窗；锁一直持有到命令事务提交。
            await repository.AcquireDelegatorLockAsync(delegatorId, ct);
        }
        if (entity.Enabled == 1 && await repository.OverlapsAsync(entity.DelegatorId, entity.StartAt, entity.EndAt,
                entity.Id == 0 ? null : entity.Id, ct))
        {
            throw new ServiceException("该委托人在所选时间段内已有生效的委托，请调整时间或先停用原委托");
        }
    }
}

/// <summary>修改委托代理 Handler</summary>
public sealed class UpdateFlowDelegateCommandHandler(
    IFlowDelegateRepository repository,
    ISystemDirectory directory,
    ICurrentUser currentUser)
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
        FlowDelegateAccess.EnsureOwned(entity, currentUser);
        FlowDelegateAccess.EnsureDelegatorUnchanged(entity, currentUser, body.DelegatorId);

        var candidate = AddFlowDelegateCommandHandler.CopyForUpdate(entity);
        await AddFlowDelegateCommandHandler.ApplyAsync(candidate, body, repository, directory, isNew: false,
            originalDelegatorId: entity.DelegatorId, originalEnabled: entity.Enabled, cancellationToken);
        if (!await repository.UpdateIfOwnedAsync(candidate, entity.DelegatorId,
                FlowDelegateAccess.ReadOwner(currentUser), cancellationToken))
        {
            throw new ConcurrencyConflictException("委托代理已被其他操作修改，请刷新后重试");
        }
        return null;
    }
}

/// <summary>删除委托代理 Handler</summary>
public sealed class DeleteFlowDelegateCommandHandler(IFlowDelegateRepository repository, ICurrentUser currentUser)
    : ICommandHandler<DeleteFlowDelegateCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteFlowDelegateCommand command,
        CancellationToken cancellationToken)
    {
        var ids = command.Ids.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return null;
        }

        // 先整批校验，确保越权 ID 不会造成合法委托被部分删除。
        foreach (var id in ids)
        {
            var entity = await repository.GetAsync(id, cancellationToken)
                         ?? throw new ServiceException("委托代理不存在或已删除");
            FlowDelegateAccess.EnsureOwned(entity, currentUser);
        }

        var deleted = await repository.DeleteIfOwnedAsync(ids, FlowDelegateAccess.ReadOwner(currentUser),
            cancellationToken);
        if (deleted != ids.Length)
        {
            throw new ConcurrencyConflictException("委托代理已被其他操作修改，请刷新后重试");
        }
        return null;
    }
}
