using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 技能包运行时目录：只暴露启用技能包的正文与资源摘要。
/// 全量结果走 <see cref="ICacheStore"/> 分钟级缓存，多实例一致性由写操作（上传/启停/删除）按模式失效保证。
/// </summary>
public sealed class AiSkillPackageCatalog(ISysAiSkillPackageRepository repository, ICacheStore cache)
    : IAiSkillPackageCatalog
{
    private static readonly TimeSpan CacheExpiry = TimeSpan.FromMinutes(5);

    /// <summary>目录全量缓存键（ID 维度查询复用该缓存过滤，避免组合爆炸）</summary>
    private const string CatalogKey = CacheConstants.AiSkillCatalogKey + "all";

    public async Task<IReadOnlyList<AiPublishedSkillPackage>> ListEnabledAsync(CancellationToken ct = default)
    {
        var cached = await cache.GetAsync<List<AiPublishedSkillPackage>>(CatalogKey, ct);
        if (cached is not null)
        {
            return cached;
        }

        var rows = (await repository.ListEnabledAsync(ct)).Select(ToPublished).ToList();
        await cache.SetAsync(CatalogKey, rows, CacheExpiry, ct);
        return rows;
    }

    public async Task<IReadOnlyList<AiPublishedSkillPackage>> ListEnabledByIdsAsync(
        IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        // 直接依赖全量缓存过滤（数据量百级），既保证命中又天然共享同一次回源
        var all = await ListEnabledAsync(ct);
        var wanted = ids.Where(id => id > 0).Distinct().ToHashSet();
        return all.Where(package => wanted.Contains(package.Id)).ToList();
    }

    /// <summary>失效目录缓存（写操作成功后调用）。</summary>
    public Task InvalidateAsync(CancellationToken ct = default)
        => cache.RemoveByPatternAsync(CacheConstants.AiSkillCatalogKey + "*", ct);

    private static AiPublishedSkillPackage ToPublished(Domain.System.SysAiSkillPackage entity)
        => new(entity.Id, entity.Name, entity.Version, entity.Description, entity.SkillMd,
            entity.GetResources().Select(resource =>
                new AiSkillResourceSummary(resource.Path, resource.Bytes, resource.Summary)).ToArray());
}
