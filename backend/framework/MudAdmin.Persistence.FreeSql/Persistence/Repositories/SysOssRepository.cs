using FreeSql;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>OSS 对象仓储实现（对应源 SysOssMapper；sys_oss 物理删除，主键由雪花 AOP 填充）</summary>
public sealed class SysOssRepository(IFreeSql fsql) : ISysOssRepository
{
    public async Task<SysOss?> GetAsync(long ossId, CancellationToken ct = default)
        => await ScopedSelect().Where(a => a.OssId == ossId).FirstAsync(ct);

    public async Task<IReadOnlyList<SysOss>> GetByIdsAsync(IReadOnlyCollection<long> ossIds,
        CancellationToken ct = default)
    {
        var idArray = ossIds as long[] ?? ossIds.ToArray();
        if (idArray.Length == 0)
        {
            return [];
        }
        return await ScopedSelect().Where(a => idArray.Contains(a.OssId)).ToListAsync(ct);
    }

    public async Task AddAsync(SysOss entity, CancellationToken ct = default)
    {
        var insert = fsql.Insert(entity);
        await insert.ExecuteAffrowsAsync(ct);
    }

    public async Task<int> DeleteAsync(IReadOnlyCollection<long> ossIds, CancellationToken ct = default)
    {
        var idArray = ossIds as long[] ?? ossIds.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        var delete = fsql.Delete<SysOss>();
        return await delete.Where(a => idArray.Contains(a.OssId)).ExecuteAffrowsAsync(ct);
    }

    private ISelect<SysOss> ScopedSelect()
        => fsql.Select<SysOss>();
}
