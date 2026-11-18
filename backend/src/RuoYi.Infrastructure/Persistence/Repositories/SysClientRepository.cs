using FreeSql;

using RuoYi.Api.Contracts.Excel;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.Api.Contracts.Persistence;
using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;

namespace RuoYi.Infrastructure.Persistence.Repositories;

/// <summary>
/// 客户端仓储实现（对应源 SysClientMapper；sys_client 有 del_flag，逻辑删除）。
/// 源端 queryByClientId 带 Spring Cache（SYS_CLIENT）；本实现由登录链路直查库（客户端数量极少），
/// 缓存化留待统一缓存策略（docs §5.5），行为等价。
/// </summary>
public sealed class SysClientRepository(IFreeSql fsql, DbSession session, IUnitOfWork unitOfWork)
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
        unitOfWork.Track(entity);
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
            .Where(a => a.Id == entity.Id)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        unitOfWork.Track(entity);
        return true;
    }

    public async Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? ids.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await Update()
            .Set(a => a.DelFlag, "1")
            .Where(a => idArray.Contains(a.Id))
            .ExecuteAffrowsAsync(ct);
    }

    private IInsert<SysClient> Insert(SysClient entity)
        => session.Transaction is null ? fsql.Insert(entity) : session.Transaction.Insert(entity);

    private IUpdate<SysClient> Update()
        => session.Transaction is null ? fsql.Update<SysClient>() : session.Transaction.Update<SysClient>();

    private ISelect<SysClient> ScopedSelect()
        => session.Transaction is null ? fsql.Select<SysClient>() : session.Transaction.Select<SysClient>();
}
