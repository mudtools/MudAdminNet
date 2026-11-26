using FreeSql;

using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>提示词仓储：稳定键唯一（含墓碑），正文更新与逻辑删除均使用 Version CAS。</summary>
public sealed class SysAiPromptRepository(IFreeSql fsql, TimeProvider timeProvider) : ISysAiPromptRepository
{
    public async Task<SysAiPrompt?> GetAsync(long id, CancellationToken ct = default)
        => await fsql.Select<SysAiPrompt>().Where(a => a.Id == id).FirstAsync(ct);

    public async Task<SysAiPrompt?> GetByKeyAsync(string promptKey, CancellationToken ct = default)
        => await fsql.Select<SysAiPrompt>().Where(a => a.PromptKey == promptKey).FirstAsync(ct);

    public async Task<bool> ExistsByKeyAsync(string promptKey, long? excludeId = null, CancellationToken ct = default)
    {
        var select = fsql.Select<SysAiPrompt>().DisableGlobalFilter().Where(a => a.PromptKey == promptKey);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.Id != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task AddAsync(SysAiPrompt entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(SysAiPrompt entity, CancellationToken ct = default)
    {
        var currentVersion = entity.Version ?? 1;
        var nextVersion = currentVersion + 1;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var affected = await fsql.Update<SysAiPrompt>()
            .Set(a => a.Name, entity.Name)
            .Set(a => a.Content, entity.Content)
            .Set(a => a.Remark, entity.Remark)
            .Set(a => a.Version, nextVersion)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.Id == entity.Id && a.Version == currentVersion)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            return false;
        }

        entity.Version = nextVersion;
        entity.UpdateTime = now;
        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<bool> DeleteAsync(SysAiPrompt entity, CancellationToken ct = default)
    {
        var currentVersion = entity.Version ?? 1;
        var nextVersion = currentVersion + 1;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var affected = await fsql.Update<SysAiPrompt>()
            .Set(a => a.DelFlag, "1")
            .Set(a => a.Version, nextVersion)
            .Set(a => a.UpdateTime, now)
            .Where(a => a.Id == entity.Id && a.Version == currentVersion)
            .ExecuteAffrowsAsync(ct);
        if (affected == 0)
        {
            return false;
        }

        entity.DelFlag = "1";
        entity.Version = nextVersion;
        entity.UpdateTime = now;
        AggregateEvents.MarkSaved(entity);
        return true;
    }
}
