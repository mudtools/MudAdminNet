using FreeSql;

using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>模型模板预设仓储；模板为只读目录，写入仅发生在安装种子补种。</summary>
public sealed class SysAiProviderModelPresetRepository(IFreeSql fsql) : ISysAiProviderModelPresetRepository
{
    public async Task<SysAiProviderModelPreset?> GetAsync(string provider, string modelName,
        CancellationToken ct = default)
        => await fsql.Select<SysAiProviderModelPreset>()
            .Where(a => a.Provider == provider && a.ModelName == modelName)
            .FirstAsync(ct);

    public async Task<bool> ExistsAsync(string provider, string modelName, CancellationToken ct = default)
        => await fsql.Select<SysAiProviderModelPreset>()
            .Where(a => a.Provider == provider && a.ModelName == modelName)
            .AnyAsync(ct);

    public async Task<IReadOnlyList<SysAiProviderModelPreset>> ListEnabledAsync(CancellationToken ct = default)
        => await fsql.Select<SysAiProviderModelPreset>()
            .OrderBy(a => a.Sort)
            .ToListAsync(ct);

    public async Task AddAsync(SysAiProviderModelPreset entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }
}
