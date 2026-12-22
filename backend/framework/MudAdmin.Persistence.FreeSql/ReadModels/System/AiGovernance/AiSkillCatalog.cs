using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 技能运行时目录：只暴露启用技能下的版本正文与资源摘要。
/// 按版本 ID 分片缓存（<c>ai:skill:catalog:{id}</c>），全量目录另用 <c>ai:skill:catalog:all</c>（仅启用技能最新版本），
/// 写操作统一按前缀失效。
/// </summary>
public sealed class AiSkillCatalog(ISysAiSkillVersionRepository versionRepository,
    ISysAiSkillRepository skillRepository, ICacheStore cache) : IAiSkillCatalog
{
    private static readonly TimeSpan CacheExpiry = TimeSpan.FromMinutes(5);

    private const string AllKey = CacheConstants.AiSkillCatalogKey + "all";

    public async Task<IReadOnlyList<AiPublishedSkill>> ListEnabledAsync(CancellationToken ct = default)
    {
        var cached = await cache.GetAsync<List<AiPublishedSkill>>(AllKey, ct);
        if (cached is not null)
        {
            return cached;
        }

        var versions = await versionRepository.ListEnabledLatestAsync(ct);
        var rows = (await ToPublishedAsync(versions, ct)).ToList();
        await cache.SetAsync(AllKey, rows, CacheExpiry, ct);
        return rows;
    }

    public async Task<IReadOnlyList<AiPublishedSkill>> ListEnabledByIdsAsync(
        IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        var wanted = ids.Where(id => id > 0).Distinct().ToArray();
        if (wanted.Length == 0)
        {
            return [];
        }

        var found = new Dictionary<long, AiPublishedSkill>();
        var missing = new List<long>();
        foreach (var id in wanted)
        {
            var cached = await cache.GetAsync<AiPublishedSkill>(IdKey(id), ct);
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
            var versions = await versionRepository.ListEnabledByIdsAsync(missing, ct);
            foreach (var published in await ToPublishedAsync(versions, ct))
            {
                found[published.Id] = published;
                await cache.SetAsync(IdKey(published.Id), published, CacheExpiry, ct);
            }
        }

        return wanted.Where(found.ContainsKey).Select(id => found[id]).ToList();
    }

    public Task InvalidateAsync(CancellationToken ct = default)
        => cache.RemoveByPatternAsync(CacheConstants.AiSkillCatalogKey + "*", ct);

    private async Task<IReadOnlyList<AiPublishedSkill>> ToPublishedAsync(IReadOnlyList<SysAiSkillVersion> versions, CancellationToken ct)
    {
        if (versions.Count == 0)
        {
            return [];
        }
        var skillIds = versions.Select(version => version.SkillId).Distinct().ToArray();
        var skills = (await skillRepository.GetByIdsAsync(skillIds, ct))
            .ToDictionary(skill => skill.Id, skill => skill.Name);
        return versions
            .Where(version => skills.ContainsKey(version.SkillId))
            .Select(version => new AiPublishedSkill(version.Id, version.SkillId,
                skills[version.SkillId], version.VersionNo, version.Description, version.SkillMd,
                version.GetResources().Select(resource =>
                    new AiSkillResourceEntry(resource.Path, resource.Bytes, resource.Summary)).ToArray(),
                version.ZipOssId,
                version.GetMetadata()))
            .ToList();
    }

    private static string IdKey(long id) => CacheConstants.AiSkillCatalogKey + id;
}
