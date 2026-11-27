using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 客户端仓储实现（对应源 SysClientMapper；sys_client 有 del_flag，逻辑删除）。
/// 策略变更登记为领域事件，由根事务提交后的消费者清除运行期缓存。
/// </summary>
public sealed class SysClientRepository(IFreeSql fsql)
    : ISysClientRepository
{
    public async Task<SysClient?> GetAsync(long id, CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.Id == id).FirstAsync(ct);

    public async Task<bool> ExistsByClientKeyAsync(string clientKey, long? excludeId = null,
        CancellationToken ct = default)
    {
        var select = ScopedSelect().Where(a => a.ClientKey == clientKey);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.Id != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task AddAsync(SysClient entity, CancellationToken ct = default)
    {
        await Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(SysClient entity, CancellationToken ct = default)
    {
        var affected = await Update()
            .Set(a => a.ClientId, entity.ClientId)
            .Set(a => a.ClientKey, entity.ClientKey)
            .Set(a => a.ClientSecret, entity.ClientSecret)
            .Set(a => a.GrantType, entity.GrantType)
            .Set(a => a.DeviceType, entity.DeviceType)
            .Set(a => a.AccessPath, entity.AccessPath)
            .Set(a => a.IpWhitelist, entity.IpWhitelist)
            .Set(a => a.ActiveTimeout, entity.ActiveTimeout)
            .Set(a => a.Timeout, entity.Timeout)
            .Set(a => a.Status, entity.Status)
            .Set(a => a.Domain, entity.Domain)
            .Set(a => a.MinClientVersion, entity.MinClientVersion)
            .Where(a => a.Id == entity.Id)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? ids.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        var entities = await ScopedSelect()
            .Where(a => idArray.Contains(a.Id))
            .ToListAsync(ct);
        foreach (var entity in entities)
        {
            entity.MarkDeleted();
            AggregateEvents.MarkSaved(entity);
        }

        return await Update()
            .Set(a => a.DelFlag, "1")
            .Where(a => idArray.Contains(a.Id))
            .ExecuteAffrowsAsync(ct);
    }

    private IInsert<SysClient> Insert(SysClient entity)
        => fsql.Insert(entity);

    private IUpdate<SysClient> Update()
        => fsql.Update<SysClient>();

    private ISelect<SysClient> ScopedSelect()
        => fsql.Select<SysClient>();
}
