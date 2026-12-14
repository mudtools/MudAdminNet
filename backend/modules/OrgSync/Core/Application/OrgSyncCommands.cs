using Microsoft.Extensions.DependencyInjection;

using Mediator;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Modules.OrgSync.Application.Ports;
using MudAdmin.Modules.OrgSync.Domain;
using MudAdmin.Modules.OrgSync.Dtos;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.OrgSync.Application;

/// <summary>新增同步源（凭据只经部署注入，不落日志）。</summary>
public sealed record CreateOrgSyncSourceCommand(OrgSyncSourceBo Body) : ICommand<long>, ITransactionalCommand;

/// <summary>修改同步源（含凭据轮换）。</summary>
public sealed record UpdateOrgSyncSourceCommand(OrgSyncSourceBo Body) : ICommand<long>, ITransactionalCommand;

/// <summary>删除同步源。</summary>
public sealed record DeleteOrgSyncSourceCommand(long SourceId) : ICommand<bool>, ITransactionalCommand;

/// <summary>更新同步开关与范围配置。</summary>
public sealed record UpdateOrgSyncSourceScopesCommand(long SourceId, bool SyncDepts, bool SyncUsers,
    string? ScopeConfig) : ICommand<bool>, ITransactionalCommand;

/// <summary>手动触发/试运行（trigger_type=manual；dry_run 缺省取配置）。</summary>
public sealed record TriggerOrgSyncRunCommand(long SourceId, string? TriggerType = null, bool? DryRun = null)
    : ICommand<OrgSyncRunResult>;

/// <summary>连通性探针（只验证凭据与令牌获取，不拉数据、不写库）。</summary>
public sealed record ProbeOrgSyncSourceCommand(long SourceId) : ICommand<object?>;

public sealed class CreateOrgSyncSourceCommandHandler(IOrgSyncSourceRepository repository)
    : ICommandHandler<CreateOrgSyncSourceCommand, long>
{
    public async ValueTask<long> Handle(CreateOrgSyncSourceCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        if (await repository.GetBySourceAsync(body.Source, cancellationToken) is not null)
        {
            throw new ServiceException($"同步源标识已存在：{body.Source}");
        }

        var entity = OrgSyncSource.Create(body.Source, body.KeyName, body.DisplayName, body.AppId, body.AppSecret,
            body.Enabled, body.SyncDepts, body.SyncUsers, body.ScopeConfig);
        await repository.AddAsync(entity, cancellationToken);
        return entity.Id;
    }
}

public sealed class UpdateOrgSyncSourceCommandHandler(IOrgSyncSourceRepository repository)
    : ICommandHandler<UpdateOrgSyncSourceCommand, long>
{
    public async ValueTask<long> Handle(UpdateOrgSyncSourceCommand command, CancellationToken cancellationToken)
    {
        var body = command.Body;
        var entity = await repository.GetByIdAsync(body.Id ?? 0, cancellationToken)
            ?? throw new ServiceException("同步源不存在或已删除");
        if (!string.IsNullOrWhiteSpace(body.AppId) || !string.IsNullOrWhiteSpace(body.AppSecret))
        {
            entity.UpdateCredentials(body.AppId, body.AppSecret);
        }

        entity.SetEnabled(body.Enabled);
        entity.SetScopes(body.SyncDepts, body.SyncUsers, body.ScopeConfig);
        await repository.UpdateAsync(entity, cancellationToken);
        return entity.Id;
    }
}

public sealed class DeleteOrgSyncSourceCommandHandler(IOrgSyncSourceRepository repository)
    : ICommandHandler<DeleteOrgSyncSourceCommand, bool>
{
    public async ValueTask<bool> Handle(DeleteOrgSyncSourceCommand command, CancellationToken cancellationToken)
    {
        await repository.DeleteAsync(command.SourceId, cancellationToken);
        return true;
    }
}

public sealed class UpdateOrgSyncSourceScopesCommandHandler(IOrgSyncSourceRepository repository)
    : ICommandHandler<UpdateOrgSyncSourceScopesCommand, bool>
{
    public async ValueTask<bool> Handle(UpdateOrgSyncSourceScopesCommand command, CancellationToken cancellationToken)
    {
        var entity = await repository.GetByIdAsync(command.SourceId, cancellationToken)
            ?? throw new ServiceException("同步源不存在或已删除");
        entity.SetScopes(command.SyncDepts, command.SyncUsers, command.ScopeConfig);
        await repository.UpdateAsync(entity, cancellationToken);
        return true;
    }
}

/// <summary>触发执行 Handler：委派 <see cref="OrgSyncExecutor"/>，本身不开事务（写入按块各自事务）。</summary>
public sealed class TriggerOrgSyncRunCommandHandler(OrgSyncExecutor executor)
    : ICommandHandler<TriggerOrgSyncRunCommand, OrgSyncRunResult>
{
    public async ValueTask<OrgSyncRunResult> Handle(TriggerOrgSyncRunCommand command, CancellationToken cancellationToken)
        => await executor.RunAsync(command.SourceId, command.TriggerType ?? OrgSyncExecutor.TriggerManual, command.DryRun,
            cancellationToken);
}

/// <summary>探针 Handler：解析 Provider 并做轻量连通性验证。</summary>
public sealed class ProbeOrgSyncSourceCommandHandler(IServiceProvider services, IOrgSyncSourceRepository repository)
    : ICommandHandler<ProbeOrgSyncSourceCommand, object?>
{
    public async ValueTask<object?> Handle(ProbeOrgSyncSourceCommand command, CancellationToken cancellationToken)
    {
        var source = await repository.GetByIdAsync(command.SourceId, cancellationToken)
            ?? throw new ServiceException("同步源不存在或已删除");
        var providerCode = source.Source.Contains(':')
            ? source.Source[..source.Source.IndexOf(':')]
            : source.Source;
        var provider = services.GetKeyedService<IOrgSyncProvider>(providerCode)
            ?? throw new ServiceException($"未找到同步源对应的 Provider：{providerCode}");
        await provider.ProbeAsync(new OrgSyncProviderConnection(source.Source, source.DisplayName, source.AppId,
            source.AppSecret, source.SyncDepts, source.SyncUsers, source.ScopeConfig), cancellationToken);
        return null;
    }
}
