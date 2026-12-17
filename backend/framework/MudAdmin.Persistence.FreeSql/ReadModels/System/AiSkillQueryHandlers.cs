using FreeSql;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 技能列表读模型（管理端，真分页）：行 = 技能资产 + 最新版本摘要 + 真实版本数与活动引用数。
/// </summary>
public sealed class GetSysAiSkillListQueryHandler(IFreeSql fsql, IAiAgentSkillStore skillStore)
    : IQueryHandler<GetAiSkillListQuery, PageResult<AiSkillVo>>
{
    public async ValueTask<PageResult<AiSkillVo>> Handle(GetAiSkillListQuery query,
        CancellationToken cancellationToken)
    {
        var name = query.Name?.Trim();
        var status = query.Status?.Trim();
        var filterStatus = !string.IsNullOrEmpty(status) && status != "-1" ? status : null;
        var select = fsql.Select<SysAiSkill>()
            .WhereIf(!string.IsNullOrEmpty(name), a => a.Name.Contains(name!))
            .WhereIf(filterStatus is not null, a => a.Status == filterStatus!)
            .WhereIf(query.BeginTime.HasValue, a => a.CreateTime >= query.BeginTime)
            .WhereIf(query.EndTime.HasValue, a => a.CreateTime < query.EndTime);
        var page = PageRequest.Of(query.Page);
        var total = await select.CountAsync(cancellationToken);
        var rows = await select.OrderByDescending(a => a.UpdateTime).OrderBy(a => a.Id)
            .Page(page.PageNum, page.PageSize).ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return PageResult.Build(new List<AiSkillVo>(), total);
        }

        var skillIds = rows.Select(row => row.Id).ToArray();
        var versions = await fsql.Select<SysAiSkillVersion>()
            .Where(version => skillIds.Contains(version.SkillId) && version.DelFlag == "0")
            .ToListAsync(cancellationToken);
        var versionsBySkill = versions.GroupBy(version => version.SkillId)
            .ToDictionary(group => group.Key,
                group => (IReadOnlyList<SysAiSkillVersion>)group.OrderByDescending(version => version.VersionNo)
                    .ToArray());
        var versionSkill = versions.ToDictionary(version => version.Id, version => version.SkillId);
        var activeRefs = await skillStore.ListActiveReferencesBySkillVersionIdsAsync(versionSkill.Keys.ToArray(),
            cancellationToken);
        var activeCounts = activeRefs
            .Where(reference => versionSkill.ContainsKey(reference.SkillVersionId))
            .GroupBy(reference => versionSkill[reference.SkillVersionId])
            .ToDictionary(group => group.Key, group => group.Count());

        var vos = rows.Select(row => ToSkillVo(row,
            versionsBySkill.GetValueOrDefault(row.Id) ?? [],
            activeCounts.GetValueOrDefault(row.Id))).ToList();
        return PageResult.Build(vos, total);
    }

    internal static AiSkillVo ToSkillVo(SysAiSkill skill, IReadOnlyList<SysAiSkillVersion> versions,
        int activeReferenceCount)
    {
        var latest = versions.Count > 0 ? versions[0] : null;
        return new AiSkillVo(
            skill.Id,
            skill.Name,
            latest?.Id ?? 0,
            latest?.VersionNo ?? 0,
            latest?.Description ?? string.Empty,
            skill.Status,
            latest?.GetResources().Count ?? 0,
            versions.Count,
            activeReferenceCount,
            skill.CreateTime ?? DateTime.MinValue,
            skill.UpdateTime,
            latest?.ZipSha256 ?? string.Empty,
            latest?.ZipSizeBytes ?? 0,
            latest?.Remark);
    }
}

/// <summary>技能详情读模型（资产 + 最新版本摘要）。</summary>
public sealed class GetSysAiSkillQueryHandler(
    ISysAiSkillRepository skillRepository,
    ISysAiSkillVersionRepository versionRepository,
    IAiAgentSkillStore skillStore)
    : IQueryHandler<GetAiSkillQuery, AiSkillVo?>
{
    public async ValueTask<AiSkillVo?> Handle(GetAiSkillQuery query, CancellationToken cancellationToken)
    {
        var skill = await skillRepository.GetAsync(query.SkillId, cancellationToken);
        if (skill is null)
        {
            return null;
        }
        var versions = await versionRepository.ListBySkillIdAsync(skill.Id, cancellationToken);
        var activeRefs = await skillStore.ListActiveReferencesBySkillVersionIdsAsync(
            versions.Select(version => version.Id).ToArray(), cancellationToken);
        return GetSysAiSkillListQueryHandler.ToSkillVo(skill, versions, activeRefs.Count);
    }
}

/// <summary>版本历史读模型（技能下全部未删除版本，版本降序）。</summary>
public sealed class GetSysAiSkillVersionsQueryHandler(
    ISysAiSkillRepository skillRepository,
    ISysAiSkillVersionRepository versionRepository,
    IAiAgentSkillStore skillStore)
    : IQueryHandler<GetAiSkillVersionsQuery, IReadOnlyList<AiSkillVersionVo>>
{
    public async ValueTask<IReadOnlyList<AiSkillVersionVo>> Handle(GetAiSkillVersionsQuery query,
        CancellationToken cancellationToken)
    {
        _ = await skillRepository.GetAsync(query.SkillId, cancellationToken)
            ?? throw new ServiceException("技能不存在");
        var versions = await versionRepository.ListBySkillIdAsync(query.SkillId, cancellationToken);
        if (versions.Count == 0)
        {
            return [];
        }
        var latestId = versions[0].Id;
        var refs = await skillStore.ListActiveReferencesBySkillVersionIdsAsync(
            versions.Select(version => version.Id).ToArray(), cancellationToken);
        var refCounts = refs.GroupBy(reference => reference.SkillVersionId)
            .ToDictionary(group => group.Key, group => group.Count());
        return versions.Select(version => new AiSkillVersionVo(
            version.Id,
            version.VersionNo,
            version.Description,
            version.ZipSizeBytes,
            version.ZipSha256,
            version.Remark,
            version.Source,
            version.CreateTime ?? DateTime.MinValue,
            version.CreateBy,
            version.Id == latestId,
            refCounts.GetValueOrDefault(version.Id),
            version.GetResources().Count)).ToArray();
    }
}

/// <summary>版本详情读模型（含正文、资源明细、最新标记与活动引用数）。</summary>
public sealed class GetSysAiSkillVersionDetailQueryHandler(
    ISysAiSkillRepository skillRepository,
    ISysAiSkillVersionRepository versionRepository,
    IAiAgentSkillStore skillStore)
    : IQueryHandler<GetAiSkillVersionDetailQuery, AiSkillVersionDetailVo>
{
    public async ValueTask<AiSkillVersionDetailVo> Handle(GetAiSkillVersionDetailQuery query,
        CancellationToken cancellationToken)
    {
        var version = await versionRepository.GetAsync(query.VersionId, cancellationToken)
                      ?? throw new ServiceException("技能版本不存在或已删除");
        var skill = await skillRepository.GetAsync(version.SkillId, cancellationToken)
                    ?? throw new ServiceException("技能不存在或已删除");
        var latest = await versionRepository.GetLatestAsync(skill.Id, cancellationToken);
        var activeRefs = (await skillStore.ListActiveReferencesBySkillVersionIdsAsync(
            [version.Id], cancellationToken)).Count;
        return SysAiSkillHandlers.ToVersionDetail(skill, version, latest is null || latest.Id == version.Id,
            activeRefs);
    }
}

/// <summary>引用影响面读模型：返回技能全部版本的全部引用（含归档）。</summary>
public sealed class GetSysAiSkillReferencesQueryHandler(
    ISysAiSkillRepository skillRepository,
    ISysAiSkillVersionRepository versionRepository,
    IAiAgentSkillStore skillStore)
    : IQueryHandler<GetAiSkillReferencesQuery, IReadOnlyList<AiSkillReferenceVo>>
{
    public async ValueTask<IReadOnlyList<AiSkillReferenceVo>> Handle(GetAiSkillReferencesQuery query,
        CancellationToken cancellationToken)
    {
        _ = await skillRepository.GetAsync(query.SkillId, cancellationToken)
            ?? throw new ServiceException("技能不存在");
        var versions = await versionRepository.ListBySkillIdAsync(query.SkillId, cancellationToken);
        var versionIds = versions.Select(version => version.Id).ToArray();
        return (await skillStore.ListReferencesBySkillVersionIdsAsync(versionIds, cancellationToken))
            .Select(reference => new AiSkillReferenceVo(
                reference.AgentId,
                reference.AgentName,
                reference.AgentKey,
                reference.AgentVersionId,
                reference.VersionNo,
                reference.Status,
                reference.SkillVersionId,
                reference.SkillVersionNo)).ToArray();
    }
}

/// <summary>版本 ZIP 下载地址读模型（presigned URL；本地存储回直链）。</summary>
public sealed class GetSysAiSkillDownloadUrlQueryHandler(
    ISysAiSkillRepository skillRepository,
    ISysAiSkillVersionRepository versionRepository,
    ISysOssRepository ossRepository,
    IOssProviderResolver ossResolver)
    : IQueryHandler<GetAiSkillDownloadUrlQuery, string>
{
    private const int DefaultExpireSeconds = 3600;
    private const int MaxExpireSeconds = 7 * 24 * 3600;

    public async ValueTask<string> Handle(GetAiSkillDownloadUrlQuery query, CancellationToken cancellationToken)
    {
        var version = await versionRepository.GetAsync(query.VersionId, cancellationToken)
                      ?? throw new ServiceException("技能版本不存在或已删除");
        _ = await skillRepository.GetAsync(version.SkillId, cancellationToken)
            ?? throw new ServiceException("技能不存在或已删除");
        var oss = await ossRepository.GetAsync(version.ZipOssId, cancellationToken)
                  ?? throw new ServiceException("技能源文件不存在或已被回收");
        var seconds = query.ExpireSeconds is > 0
            ? Math.Min(query.ExpireSeconds.Value, MaxExpireSeconds)
            : DefaultExpireSeconds;
        var provider = await ossResolver.ResolveAsync(oss.Service, cancellationToken);
        return await provider.GetPresignedUrlAsync(oss.FileName, TimeSpan.FromSeconds(seconds), cancellationToken);
    }
}

/// <summary>单个文本资源内容预览读模型。</summary>
public sealed class GetSysAiSkillResourceContentQueryHandler(
    ISysAiSkillVersionRepository versionRepository,
    ISysOssRepository ossRepository,
    IOssProviderResolver ossResolver,
    IOptionsMonitor<AiOptions> aiOptions)
    : IQueryHandler<GetAiSkillResourceContentQuery, AiSkillResourceContentVo>
{
    public async ValueTask<AiSkillResourceContentVo> Handle(GetAiSkillResourceContentQuery query,
        CancellationToken cancellationToken)
    {
        var version = await versionRepository.GetAsync(query.VersionId, cancellationToken)
                      ?? throw new ServiceException("技能版本不存在或已删除");
        var oss = await ossRepository.GetAsync(version.ZipOssId, cancellationToken)
                  ?? throw new ServiceException("技能源文件不存在或已被回收");
        var provider = await ossResolver.ResolveAsync(oss.Service, cancellationToken);
        var result = await provider.GetAsync(oss.FileName, cancellationToken);
        if (result.Content is null)
        {
            throw new ServiceException("读取技能源文件失败，请稍后重试");
        }
        var resource = AiSkillZipValidator.ReadTextResource(result.Content, query.Path,
            aiOptions.CurrentValue.Skill);
        return new AiSkillResourceContentVo(resource.Path, resource.Bytes, resource.Content);
    }
}

/// <summary>
/// 已绑定技能版本解析读模型：供智能体弹窗区分「最新 / 有待升级版本 / 已停用 / 已删除」。
/// </summary>
public sealed class GetSysAiSkillBindInfoQueryHandler(
    ISysAiSkillRepository skillRepository,
    ISysAiSkillVersionRepository versionRepository)
    : IQueryHandler<GetAiSkillBindInfoQuery, IReadOnlyList<AiSkillBindInfoVo>>
{
    public async ValueTask<IReadOnlyList<AiSkillBindInfoVo>> Handle(GetAiSkillBindInfoQuery query,
        CancellationToken cancellationToken)
    {
        var ids = query.VersionIds.Where(id => id > 0).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }
        var versions = (await versionRepository.GetByIdsIncludingDeletedAsync(ids, cancellationToken))
            .ToDictionary(version => version.Id);
        var skillIds = versions.Values.Select(version => version.SkillId).Distinct().ToArray();
        var skills = (await skillRepository.GetByIdsIncludingDeletedAsync(skillIds, cancellationToken))
            .ToDictionary(skill => skill.Id);
        var latestBySkill = new Dictionary<long, SysAiSkillVersion?>();
        foreach (var skillId in skills.Keys)
        {
            latestBySkill[skillId] = await versionRepository.GetLatestAsync(skillId, cancellationToken);
        }

        var result = new List<AiSkillBindInfoVo>(ids.Length);
        foreach (var id in ids)
        {
            if (!versions.TryGetValue(id, out var version))
            {
                result.Add(new AiSkillBindInfoVo(id, 0, string.Empty, 0, string.Empty, null, null,
                    string.Empty, Deleted: true));
                continue;
            }
            skills.TryGetValue(version.SkillId, out var skill);
            var deleted = version.DelFlag != "0" || skill is null || skill.DelFlag != "0";
            var latest = skill is null ? null : latestBySkill.GetValueOrDefault(skill.Id);
            result.Add(new AiSkillBindInfoVo(
                version.Id,
                version.SkillId,
                skill?.Name ?? string.Empty,
                version.VersionNo,
                version.Description,
                latest?.Id,
                latest?.VersionNo,
                skill?.Status ?? string.Empty,
                deleted));
        }
        return result;
    }
}
