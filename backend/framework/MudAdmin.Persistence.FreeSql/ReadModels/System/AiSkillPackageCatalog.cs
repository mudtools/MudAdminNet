using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 技能包运行时目录：只暴露启用技能包的正文与资源摘要。
/// <para>
/// 缓存按 <b>版本行 ID</b> 分片（<c>ai:skill:catalog:{id}</c>）：对话按引用 ID 精确命中，
/// 不会因为一个技能变更就需要回源全部技能正文，也不会把全量正文塞进单条大 key。
/// 全量视图（工具授权目录用）另有 <c>ai:skill:catalog:all</c>，写操作统一按前缀失效。
/// </para>
/// </summary>
public sealed class AiSkillPackageCatalog(ISysAiSkillPackageRepository repository, ICacheStore cache)
    : IAiSkillPackageCatalog
{
    private static readonly TimeSpan CacheExpiry = TimeSpan.FromMinutes(5);

    /// <summary>目录全量缓存键（管理侧列目录用）</summary>
    private const string AllKey = CacheConstants.AiSkillCatalogKey + "all";

    public async Task<IReadOnlyList<AiPublishedSkillPackage>> ListEnabledAsync(CancellationToken ct = default)
    {
        var cached = await cache.GetAsync<List<AiPublishedSkillPackage>>(AllKey, ct);
        if (cached is not null)
        {
            return cached;
        }

        var rows = (await repository.ListEnabledAsync(ct)).Select(ToPublished).ToList();
        await cache.SetAsync(AllKey, rows, CacheExpiry, ct);
        return rows;
    }

    public async Task<IReadOnlyList<AiPublishedSkillPackage>> ListEnabledByIdsAsync(
        IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        var wanted = ids.Where(id => id > 0).Distinct().ToArray();
        if (wanted.Length == 0)
        {
            return [];
        }

        var found = new Dictionary<long, AiPublishedSkillPackage>();
        var missing = new List<long>();
        foreach (var id in wanted)
        {
            var cached = await cache.GetAsync<AiPublishedSkillPackage>(IdKey(id), ct);
            if (cached is null)
            {
                missing.Add(id);
            }
            else
            {
                found[id] = cached;
            }
        }

        if (missing.Count > 0)
        {
            var rows = await repository.ListEnabledByIdsAsync(missing, ct);
            foreach (var row in rows)
            {
                var published = ToPublished(row);
                found[row.Id] = published;
                await cache.SetAsync(IdKey(row.Id), published, CacheExpiry, ct);
            }
            // 未命中（已停用/已删除）不缓存空值：管理操作会主动失效，空值缓存反而延长错误窗口
        }

        return wanted.Where(found.ContainsKey).Select(id => found[id]).ToList();
    }

    /// <summary>失效目录缓存（写操作成功后调用）；前缀覆盖 ID 分片与全量键。</summary>
    public Task InvalidateAsync(CancellationToken ct = default)
        => cache.RemoveByPatternAsync(CacheConstants.AiSkillCatalogKey + "*", ct);

    private static string IdKey(long id) => CacheConstants.AiSkillCatalogKey + id;

    private static AiPublishedSkillPackage ToPublished(Domain.System.SysAiSkillPackage entity)
        => new(entity.Id, entity.Name, entity.Version, entity.Description, entity.SkillMd,
            entity.GetResources().Select(resource =>
                new AiSkillResourceSummary(resource.Path, resource.Bytes, resource.Summary)).ToArray());
}
