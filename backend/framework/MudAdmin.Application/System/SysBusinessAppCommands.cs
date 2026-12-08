using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Application.System;

/// <summary>新增业务应用（编码永久唯一；允许草稿阶段暂不配置可见范围）。</summary>
public sealed record AddSysBusinessAppCommand(SysBusinessAppBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>修改业务应用（编码不可修改；可见范围随聚合同批替换）。</summary>
public sealed record UpdateSysBusinessAppCommand(SysBusinessAppBo Body) : ICommand<object?>, ITransactionalCommand;

/// <summary>替换业务应用菜单归属（完整目标集合，未包含的旧菜单自动解除归属）。</summary>
public sealed record UpdateSysBusinessAppMenusCommand(long Id, SysBusinessAppMenusBo Body)
    : ICommand<object?>, ITransactionalCommand;

/// <summary>发布业务应用（要求至少一个正常业务菜单和一个可见范围）。</summary>
public sealed record PublishSysBusinessAppCommand(long Id, int? Version) : ICommand<object?>, ITransactionalCommand;

/// <summary>下架业务应用（立即从目录、路由和深链移除）。</summary>
public sealed record OfflineSysBusinessAppCommand(long Id, int? Version) : ICommand<object?>, ITransactionalCommand;

/// <summary>删除业务应用（仅未发布或已下架且无关联菜单的应用）。</summary>
public sealed record DeleteSysBusinessAppCommand(long[] Ids) : ICommand<object?>, ITransactionalCommand;

/// <summary>新增业务应用 Handler：编码唯一 → 统一装配聚合与可见范围。</summary>
public sealed class AddSysBusinessAppCommandHandler(
    ISysBusinessAppRepository repository,
    ISysBusinessAppReferenceReader referenceReader)
    : ICommandHandler<AddSysBusinessAppCommand, object?>
{
    public async ValueTask<object?> Handle(AddSysBusinessAppCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var code = body.Code?.Trim();
        if (string.IsNullOrEmpty(code))
        {
            throw new ServiceException("应用编码不能为空");
        }
        if (await repository.GetByCodeAsync(code, cancellationToken) is not null)
        {
            throw new ServiceException($"新增业务应用'{body.Name}'失败，应用编码已存在");
        }
        if (body.OwnerUserId is not { } ownerUserId || ownerUserId <= 0)
        {
            throw new ServiceException("应用负责人不能为空");
        }

        var entity = SysBusinessApp.Create(code, body.Name, ownerUserId, body.Description);
        entity.ReplaceScopes(ToScopes(body.Scopes));
        await EnsureReferencesValidAsync(referenceReader, entity, cancellationToken);
        await repository.AddAsync(entity, cancellationToken);
        return null;
    }

    internal static async Task EnsureReferencesValidAsync(ISysBusinessAppReferenceReader referenceReader,
        SysBusinessApp entity, CancellationToken ct)
    {
        var issues = await referenceReader.ValidateAsync(entity.OwnerUserId, entity.Scopes, ct);
        if (issues.Count > 0)
        {
            throw new ServiceException(string.Join("；", issues));
        }
    }

    internal static IEnumerable<SysBusinessAppScope> ToScopes(IEnumerable<SysBusinessAppScopeBo>? scopes)
        => (scopes ?? []).Select(scope => new SysBusinessAppScope
        {
            ScopeType = scope.ScopeType ?? string.Empty,
            ScopeId = scope.ScopeId
        });
}

/// <summary>修改业务应用 Handler：加载聚合 → 强 CAS 期望版本 → 领域行为 → 版本 CAS 保存。</summary>
public sealed class UpdateSysBusinessAppCommandHandler(
    ISysBusinessAppRepository repository,
    ISysBusinessAppReferenceReader referenceReader)
    : ICommandHandler<UpdateSysBusinessAppCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateSysBusinessAppCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (body.Id is not { } id)
        {
            throw new ServiceException("业务应用主键不能为空");
        }
        if (body.OwnerUserId is not { } ownerUserId || ownerUserId <= 0)
        {
            throw new ServiceException("应用负责人不能为空");
        }

        var entity = await repository.GetAsync(id, cancellationToken) ?? throw new ServiceException("业务应用不存在，无法修改");
        entity.MarkExpectedVersion(body.Version);
        entity.UpdateDetails(body.Name, ownerUserId, body.Description);
        entity.ReplaceScopes(AddSysBusinessAppCommandHandler.ToScopes(body.Scopes));
        await AddSysBusinessAppCommandHandler.EnsureReferencesValidAsync(referenceReader, entity,
            cancellationToken);

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return null;
    }
}

/// <summary>
/// 替换菜单归属 Handler：菜单必须存在、为目录/菜单且已归属业务域；
/// 已被其他应用占用的菜单整体拒绝，避免隐式抢占。
/// </summary>
public sealed class UpdateSysBusinessAppMenusCommandHandler(
    ISysBusinessAppRepository repository,
    ISysMenuRepository menuRepository,
    ISysMenuReader menuReader)
    : ICommandHandler<UpdateSysBusinessAppMenusCommand, object?>
{
    public async ValueTask<object?> Handle(UpdateSysBusinessAppMenusCommand command,
        CancellationToken cancellationToken)
    {
        var entity = await repository.GetAsync(command.Id, cancellationToken)
                     ?? throw new ServiceException("业务应用不存在，无法配置菜单");
        entity.MarkExpectedVersion(command.Body.Version);

        var targetIds = command.Body.MenuIds?.Distinct().ToArray() ?? [];
        var targetMenus = await menuRepository.GetByIdsAsync(targetIds, cancellationToken);
        if (targetMenus.Count != targetIds.Length)
        {
            throw new ServiceException("存在不可用的菜单，请刷新后重试");
        }
        foreach (var menu in targetMenus)
        {
            await SysBusinessAppMenuGuard.EnsureAssignableAsync(menuRepository, menu, entity.Id,
                cancellationToken);
        }

        // 旧归属中不在目标集合内的菜单显式解除，避免下架应用后仍残留可见入口。
        var previous = await menuRepository.GetByBusinessAppAsync(entity.Id, cancellationToken);
        var targetSet = targetIds.ToHashSet();
        foreach (var menu in previous.Where(menu =>
                     menu.MenuType is SystemConstants.TypeDir or SystemConstants.TypeMenu
                     && !targetSet.Contains(menu.MenuId)))
        {
            menu.AssignToBusinessApp(null);
            if (!await menuRepository.UpdateAsync(menu, cancellationToken))
            {
                throw new ServiceException("操作失败");
            }
            await UpdateChildButtonBoundariesAsync(menuRepository, menu, cancellationToken);
        }
        foreach (var menu in targetMenus.Where(menu => menu.BusinessAppId != entity.Id))
        {
            menu.AssignToBusinessApp(entity.Id);
            if (!await menuRepository.UpdateAsync(menu, cancellationToken))
            {
                throw new ServiceException("操作失败");
            }
            await UpdateChildButtonBoundariesAsync(menuRepository, menu, cancellationToken);
        }

        await SysBusinessAppMenuGuard.EnsurePublishedIntegrityAsync(repository, menuReader, [entity.Id],
            cancellationToken);
        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return null;
    }

    private static async Task UpdateChildButtonBoundariesAsync(ISysMenuRepository repository,
        SysMenu parent, CancellationToken ct)
    {
        var children = await repository.GetByParentIdAsync(parent.MenuId, ct);
        foreach (var child in children.Where(child => child.MenuType == SystemConstants.TypeButton))
        {
            child.InheritDomainBoundary(parent);
            if (!await repository.UpdateAsync(child, ct))
            {
                throw new ServiceException("操作失败");
            }
        }
    }
}

/// <summary>发布业务应用 Handler：至少一个正常业务菜单与一个可见范围。</summary>
public sealed class PublishSysBusinessAppCommandHandler(
    ISysBusinessAppRepository repository,
    ISysMenuReader menuReader,
    ISysBusinessAppReferenceReader referenceReader)
    : ICommandHandler<PublishSysBusinessAppCommand, object?>
{
    public async ValueTask<object?> Handle(PublishSysBusinessAppCommand command, CancellationToken cancellationToken)
    {
        var entity = await repository.GetAsync(command.Id, cancellationToken)
                     ?? throw new ServiceException("业务应用不存在");
        entity.MarkExpectedVersion(command.Version);
        await AddSysBusinessAppCommandHandler.EnsureReferencesValidAsync(referenceReader, entity,
            cancellationToken);
        var usableMenus = await menuReader.CountBusinessAppMenusAsync(entity.Id, true, cancellationToken);
        if (usableMenus == 0 || !await menuReader.HasValidBusinessAppEntryAsync(entity.Id, cancellationToken))
        {
            throw new DomainException("业务应用至少需要一个目录链完整的有效菜单入口");
        }
        entity.Publish((int)usableMenus);

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return null;
    }
}

/// <summary>下架业务应用 Handler。</summary>
public sealed class OfflineSysBusinessAppCommandHandler(ISysBusinessAppRepository repository)
    : ICommandHandler<OfflineSysBusinessAppCommand, object?>
{
    public async ValueTask<object?> Handle(OfflineSysBusinessAppCommand command, CancellationToken cancellationToken)
    {
        var entity = await repository.GetAsync(command.Id, cancellationToken)
                     ?? throw new ServiceException("业务应用不存在");
        entity.MarkExpectedVersion(command.Version);
        entity.Offline();

        if (!await repository.UpdateAsync(entity, cancellationToken))
        {
            throw new ConcurrencyConflictException();
        }
        return null;
    }
}

/// <summary>删除业务应用 Handler：批量全有或全无；仅未发布或已下架且无关联菜单的应用。</summary>
public sealed class DeleteSysBusinessAppCommandHandler(
    ISysBusinessAppRepository repository,
    ISysMenuReader menuReader)
    : ICommandHandler<DeleteSysBusinessAppCommand, object?>
{
    public async ValueTask<object?> Handle(DeleteSysBusinessAppCommand command, CancellationToken cancellationToken)
    {
        var ids = command.Ids.Where(id => id > 0).Distinct().ToArray();
        if (ids.Length == 0)
        {
            throw new ServiceException("请选择要删除的业务应用");
        }

        foreach (var id in ids)
        {
            var entity = await repository.GetAsync(id, cancellationToken)
                         ?? throw new ServiceException("业务应用不存在或已删除");
            var menuCount = await menuReader.CountBusinessAppMenusAsync(id, false, cancellationToken);
            try
            {
                entity.EnsureDeletable((int)menuCount);
            }
            catch (DomainException ex)
            {
                throw new ServiceException($"业务应用'{entity.Name}'无法删除：{ex.Message}");
            }
            if (!await repository.DeleteAsync(id, cancellationToken))
            {
                throw new ConcurrencyConflictException();
            }
        }
        return null;
    }
}
