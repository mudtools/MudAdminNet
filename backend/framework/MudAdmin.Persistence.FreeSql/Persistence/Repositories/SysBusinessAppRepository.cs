using FreeSql;

using MudAdmin.Api.Contracts.Notifications;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 业务应用仓储实现：聚合加载（含可见范围）、编码唯一判定、版本 CAS 保存与范围整批替换。
/// 事务由 Scoped IFreeSql（UnitOfWorkManager 代理）随当前工作单元自动传递。
/// </summary>
public sealed class SysBusinessAppRepository(IFreeSql fsql) : ISysBusinessAppRepository
{
    public async Task<SysBusinessApp?> GetAsync(long id, CancellationToken ct = default)
    {
        var entity = await fsql.Select<SysBusinessApp>().Where(a => a.Id == id).FirstAsync(ct);
        if (entity is null)
        {
            return null;
        }
        entity.ReplaceScopes(await fsql.Select<SysBusinessAppScope>()
            .Where(a => a.BusinessAppId == id)
            .ToListAsync(ct));
        return entity;
    }

    public async Task<SysBusinessApp?> GetByCodeAsync(string code, CancellationToken ct = default)
        => await fsql.Select<SysBusinessApp>().Where(a => a.Code == code).FirstAsync(ct);

    public async Task AddAsync(SysBusinessApp entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        await InsertScopesAsync(entity, ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(SysBusinessApp entity, CancellationToken ct = default)
    {
        var currentVersion = entity.Version ?? 1;
        var nextVersion = currentVersion + 1;
        var affected = await fsql.Update<SysBusinessApp>()
            .Set(a => a.Name, entity.Name)
            .Set(a => a.OwnerUserId, entity.OwnerUserId)
            .Set(a => a.Status, entity.Status)
            .Set(a => a.Description, entity.Description)
            .Set(a => a.Version, nextVersion)
            .Where(a => a.Id == entity.Id && a.Version == currentVersion)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            return false;
        }

        await fsql.Delete<SysBusinessAppScope>()
            .Where(a => a.BusinessAppId == entity.Id)
            .ExecuteAffrowsAsync(ct);
        await InsertScopesAsync(entity, ct);

        entity.Version = nextVersion;
        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<bool> DeleteAsync(long id, CancellationToken ct = default)
    {
        var affected = await fsql.Delete<SysBusinessApp>()
            .Where(a => a.Id == id
                        && (a.Status == SysBusinessAppStatuses.Draft || a.Status == SysBusinessAppStatuses.Offline))
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            return false;
        }
        await fsql.Delete<SysBusinessAppScope>().Where(a => a.BusinessAppId == id).ExecuteAffrowsAsync(ct);
        return true;
    }

    private async Task InsertScopesAsync(SysBusinessApp entity, CancellationToken ct)
    {
        if (entity.Scopes.Count == 0)
        {
            return;
        }
        foreach (var scope in entity.Scopes)
        {
            scope.BusinessAppId = entity.Id;
        }
        await fsql.Insert<SysBusinessAppScope>(entity.Scopes.ToList()).ExecuteAffrowsAsync(ct);
    }
}
