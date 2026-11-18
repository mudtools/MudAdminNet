using FreeSql;
using RuoYi.Api.Contracts.Excel;
using RuoYi.Api.Contracts.Notifications;
using RuoYi.Api.Contracts.Persistence;
using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;

namespace RuoYi.Infrastructure.Persistence.Repositories;

/// <summary>
/// 参数配置仓储实现（对应源 SysConfigMapper）。
/// 仓储硬约束：事务经 <see cref="DbSession"/> 显式传递（IDbTransaction 重载，
/// 不依赖线程本地）；sys_config 无 del_flag（物理删除）亦无 Version 列（不做乐观锁 CAS）。
/// 无数据权限（源端 @DataPermission 未作用于 config 列表）。
/// </summary>
public sealed class SysConfigRepository(IFreeSql fsql, DbSession session, IUnitOfWork unitOfWork) : ISysConfigRepository
{
    public async Task<SysConfig?> GetAsync(long id, CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.ConfigId == id).FirstAsync(ct);

    public async Task<SysConfig?> GetByKeyAsync(string configKey, CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.ConfigKey == configKey).FirstAsync(ct);

    public async Task<bool> ExistsByKeyAsync(string configKey, long? excludeId = null, CancellationToken ct = default)
    {
        var select = ScopedSelect().Where(a => a.ConfigKey == configKey);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.ConfigId != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task AddAsync(SysConfig entity, CancellationToken ct = default)
    {
        await Insert(entity).ExecuteAffrowsAsync(ct);
        unitOfWork.Track(entity);
    }

    public async Task<bool> UpdateAsync(SysConfig entity, CancellationToken ct = default)
    {
        var affected = await Update()
            .Set(a => a.ConfigName, entity.ConfigName)
            .Set(a => a.ConfigKey, entity.ConfigKey)
            .Set(a => a.ConfigValue, entity.ConfigValue)
            .Set(a => a.ConfigType, entity.ConfigType)
            .Set(a => a.Remark, entity.Remark)
            .Where(a => a.ConfigId == entity.ConfigId)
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

        return await Delete()
            .Where(a => idArray.Contains(a.ConfigId))
            .ExecuteAffrowsAsync(ct);
    }

    private IInsert<SysConfig> Insert(SysConfig entity)
        => session.Transaction is null ? fsql.Insert(entity) : session.Transaction.Insert(entity);

    private IUpdate<SysConfig> Update()
        => session.Transaction is null ? fsql.Update<SysConfig>() : session.Transaction.Update<SysConfig>();

    private IDelete<SysConfig> Delete()
        => session.Transaction is null ? fsql.Delete<SysConfig>() : session.Transaction.Delete<SysConfig>();

    private ISelect<SysConfig> ScopedSelect()
        => session.Transaction is null ? fsql.Select<SysConfig>() : session.Transaction.Select<SysConfig>();
}