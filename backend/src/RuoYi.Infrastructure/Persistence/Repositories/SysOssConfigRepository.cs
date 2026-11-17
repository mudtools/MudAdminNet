using FreeSql;
using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;
using RuoYi.SharedKernel.Constants;

namespace RuoYi.Infrastructure.Persistence.Repositories;

/// <summary>
/// 对象存储配置仓储实现（对应源 SysOssConfigMapper；sys_oss_config 逻辑删除）。
/// 默认配置以 status = Y 标识（源端「是否默认（Y=是,N=否）」）。
/// </summary>
public sealed class SysOssConfigRepository(IFreeSql fsql, DbSession session) : ISysOssConfigRepository
{
    public async Task<SysOssConfig?> GetAsync(long ossConfigId, CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.OssConfigId == ossConfigId).FirstAsync(ct);

    public async Task<SysOssConfig?> GetByKeyAsync(string configKey, CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.ConfigKey == configKey).FirstAsync(ct);

    public async Task<SysOssConfig?> GetDefaultAsync(CancellationToken ct = default)
        => await ScopedSelect()
            .Where(a => a.Status == SystemConstants.YES)
            .OrderBy(a => a.OssConfigId)
            .FirstAsync(ct);

    public async Task<bool> ExistsByKeyAsync(string configKey, long? excludeId = null,
        CancellationToken ct = default)
    {
        var select = ScopedSelect().Where(a => a.ConfigKey == configKey);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.OssConfigId != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task AddAsync(SysOssConfig entity, CancellationToken ct = default)
    {
        var insert = session.Transaction is null ? fsql.Insert(entity) : session.Transaction.Insert(entity);
        await insert.ExecuteAffrowsAsync(ct);
    }

    public async Task<bool> UpdateAsync(SysOssConfig entity, CancellationToken ct = default)
    {
        var update = session.Transaction is null ? fsql.Update<SysOssConfig>() : session.Transaction.Update<SysOssConfig>();
        var affected = await update
            .Set(a => a.ConfigKey, entity.ConfigKey)
            .Set(a => a.AccessKey, entity.AccessKey)
            .Set(a => a.SecretKey, entity.SecretKey)
            .Set(a => a.BucketName, entity.BucketName)
            .Set(a => a.Prefix, entity.Prefix)
            .Set(a => a.Domain, entity.Domain)
            .Set(a => a.Endpoint, entity.Endpoint)
            .Set(a => a.IsHttps, entity.IsHttps)
            .Set(a => a.Region, entity.Region)
            .Set(a => a.Status, entity.Status)
            .Set(a => a.Ext1, entity.Ext1)
            .Set(a => a.Ext2, entity.Ext2)
            .Set(a => a.Remark, entity.Remark)
            .Where(a => a.OssConfigId == entity.OssConfigId)
            .ExecuteAffrowsAsync(ct);

        return affected > 0;
    }

    public async Task<int> SetAllStatusAsync(string status, CancellationToken ct = default)
    {
        var update = session.Transaction is null ? fsql.Update<SysOssConfig>() : session.Transaction.Update<SysOssConfig>();
        return await update.Set(a => a.Status, status).Where(a => a.OssConfigId > 0).ExecuteAffrowsAsync(ct);
    }

    public async Task<int> DeleteAsync(IReadOnlyCollection<long> ossConfigIds, CancellationToken ct = default)
    {
        var idArray = ossConfigIds as long[] ?? ossConfigIds.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        var update = session.Transaction is null ? fsql.Update<SysOssConfig>() : session.Transaction.Update<SysOssConfig>();
        return await update
            .Set(a => a.DelFlag, "1")
            .Where(a => idArray.Contains(a.OssConfigId))
            .ExecuteAffrowsAsync(ct);
    }

    private ISelect<SysOssConfig> ScopedSelect()
        => session.Transaction is null ? fsql.Select<SysOssConfig>() : session.Transaction.Select<SysOssConfig>();
}
