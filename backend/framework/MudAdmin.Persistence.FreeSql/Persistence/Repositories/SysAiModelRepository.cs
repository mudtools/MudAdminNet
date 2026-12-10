using FreeSql;

using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence.UnitOfWork;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// AI 模型仓储实现（sys_ai_model；逻辑删除由 del_flag 全局过滤器承载）。
/// <para>
/// 更新必须走实体路径（<c>SetSource</c>）：<c>[EncryptField]</c> 的列加密挂在 <c>Aop.AuditValue</c> 上，
/// 逐列 <c>Set(列, 值)</c> 不会触发加密，密钥会以明文落库（docs/需求说明-05-AI.md R5）。
/// </para>
/// </summary>
public sealed class SysAiModelRepository(IFreeSql fsql) : ISysAiModelRepository
{
    public async Task<SysAiModel?> GetAsync(long id, CancellationToken ct = default)
    {
        SysAiModel? entity = await ScopedSelect().Where(a => a.Id == id).FirstAsync(ct);
        return entity;
    }

    public async Task<SysAiModel?> GetByKeyAsync(string modelKey, CancellationToken ct = default)
    {
        SysAiModel? entity = await ScopedSelect().Where(a => a.ModelKey == modelKey).FirstAsync(ct);
        return entity;
    }

    public async Task<SysAiModel?> GetDefaultAsync(string modelType, CancellationToken ct = default)
    {
        var type = SysAiModel.NormalizeModelType(modelType);
        SysAiModel? entity = await ScopedSelect()
            .Where(a => a.ModelType == type && a.IsDefault == SystemConstants.Yes && a.Status == SystemConstants.Normal)
            .OrderBy(a => a.Id)
            .FirstAsync(ct);
        return entity;
    }

    public async Task<IReadOnlyList<SysAiModel>> ListEnabledAsync(CancellationToken ct = default)
        => await ScopedSelect()
            .Where(a => a.ModelType == SysAiModel.ChatModelType && a.Status == SystemConstants.Normal)
            .OrderByDescending(a => a.IsDefault)
            .OrderBy(a => a.Id)
            .ToListAsync(ct);

    public async Task<bool> ExistsByKeyAsync(string modelKey, long? excludeId = null, CancellationToken ct = default)
    {
        var select = ScopedSelect().Where(a => a.ModelKey == modelKey);
        if (excludeId.HasValue)
        {
            select = select.Where(a => a.Id != excludeId.Value);
        }
        return await select.AnyAsync(ct);
    }

    public async Task AddAsync(SysAiModel entity, CancellationToken ct = default)
    {
        await fsql.Insert(entity).ExecuteAffrowsAsync(ct);
        AggregateEvents.MarkSaved(entity);
    }

    public async Task<bool> UpdateAsync(SysAiModel entity, CancellationToken ct = default)
    {
        var affected = await fsql.Update<SysAiModel>()
            .SetSource(entity)
            .ExecuteAffrowsAsync(ct);

        if (affected == 0)
        {
            return false;
        }

        AggregateEvents.MarkSaved(entity);
        return true;
    }

    public async Task<int> SetAllDefaultAsync(string modelType, bool isDefault, CancellationToken ct = default)
    {
        var type = SysAiModel.NormalizeModelType(modelType);
        var value = isDefault ? SystemConstants.Yes : SystemConstants.No;
        return await fsql.Update<SysAiModel>()
            .Set(a => a.IsDefault, value)
            .Where(a => a.ModelType == type && a.Id > 0)
            .ExecuteAffrowsAsync(ct);
    }

    public async Task<int> ClearFallbackReferencesAsync(IReadOnlyCollection<string> modelKeys,
        CancellationToken ct = default)
    {
        var keys = modelKeys as string[] ?? modelKeys.ToArray();
        if (keys.Length == 0)
        {
            return 0;
        }

        var removed = keys.ToHashSet(StringComparer.Ordinal);
        var candidates = await fsql.Select<SysAiModel>()
            .Where(a => a.FallbackChainJson != null)
            .ToListAsync(ct);

        var affected = new List<SysAiModel>();
        foreach (var item in candidates)
        {
            var chain = item.GetFallbackChain();
            var remaining = chain.Where(key => !removed.Contains(key)).ToArray();
            if (remaining.Length == chain.Count)
            {
                continue;
            }
            item.FallbackChainJson = SysAiModel.SerializeFallbackChain(remaining, item.ModelKey);
            affected.Add(item);
        }

        var rows = 0;
        foreach (var item in affected)
        {
            rows += await fsql.Update<SysAiModel>()
                .Set(a => a.FallbackChainJson, item.FallbackChainJson)
                .Where(a => a.Id == item.Id)
                .ExecuteAffrowsAsync(ct);
        }
        return rows;
    }

    public async Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        var idArray = ids as long[] ?? ids.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }

        return await fsql.Update<SysAiModel>()
            .Set(a => a.DelFlag, "1")
            .Where(a => idArray.Contains(a.Id))
            .ExecuteAffrowsAsync(ct);
    }

    private ISelect<SysAiModel> ScopedSelect() => fsql.Select<SysAiModel>();
}
