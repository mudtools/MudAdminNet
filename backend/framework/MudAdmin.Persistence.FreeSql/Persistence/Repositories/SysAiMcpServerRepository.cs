using FreeSql;

using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>MCP 服务仓储；更新走实体路径以触发 Header 加密，并以 Version 执行 CAS。</summary>
public sealed class SysAiMcpServerRepository(IFreeSql fsql) : ISysAiMcpServerRepository
{
    public async Task<SysAiMcpServer?> GetAsync(long id, CancellationToken ct = default)
        => await fsql.Select<SysAiMcpServer>().Where(a => a.Id == id).FirstAsync(ct);

    public async Task<SysAiMcpServer?> GetForUpdateAsync(long id, CancellationToken ct = default)
        => await fsql.Select<SysAiMcpServer>().Where(a => a.Id == id).ForUpdate().FirstAsync(ct);

    public async Task<bool> ExistsByNameAsync(string name, long? excludeId = null, CancellationToken ct = default)
    {
        var select = fsql.Select<SysAiMcpServer>().DisableGlobalFilter().Where(a => a.Name == name);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.Id != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task<IReadOnlyList<SysAiMcpServer>> ListEnabledAsync(CancellationToken ct = default)
        => await fsql.Select<SysAiMcpServer>()
            .Where(a => a.Status == SystemConstants.Normal)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

    public async Task AddAsync(SysAiMcpServer entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(SysAiMcpServer entity, CancellationToken ct = default)
    {
        var currentVersion = entity.Version ?? 1;
        var originalVersion = entity.Version;
        entity.Version = currentVersion + 1;
        var success = false;
        try
        {
            var affected = await fsql.Update<SysAiMcpServer>()
                .SetSource(entity)
                .Where(a => a.Id == entity.Id && a.Version == currentVersion)
                .ExecuteAffrowsAsync(ct);
            if (affected == 0)
            {
                return false;
            }
            success = true;
            AggregateEvents.MarkSaved(entity);
            return true;
        }
        finally
        {
            if (!success)
            {
                entity.Version = originalVersion;
            }
        }
    }

    public async Task<bool> DeleteAsync(SysAiMcpServer entity, CancellationToken ct = default)
    {
        var currentVersion = entity.Version ?? 1;
        var originalVersion = entity.Version;
        var originalDelFlag = entity.DelFlag;
        entity.DelFlag = "1";
        entity.Version = currentVersion + 1;
        var success = false;
        try
        {
            var affected = await fsql.Update<SysAiMcpServer>()
                .SetSource(entity)
                .Where(a => a.Id == entity.Id && a.Version == currentVersion)
                .ExecuteAffrowsAsync(ct);
            if (affected == 0)
            {
                return false;
            }
            success = true;
            AggregateEvents.MarkSaved(entity);
            return true;
        }
        finally
        {
            if (!success)
            {
                entity.Version = originalVersion;
                entity.DelFlag = originalDelFlag;
            }
        }
    }
}
