using FreeSql;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

using MudAdmin.Application.Ai.Ports;
namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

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

/// <summary>版本详情读模型（含正文、资源明细、最新标记、活动引用数与依赖诊断）。</summary>
public sealed class GetSysAiSkillVersionDetailQueryHandler(
    ISysAiSkillRepository skillRepository,
    ISysAiSkillVersionRepository versionRepository,
    IAiAgentSkillStore skillStore,
    AiSkillDependencyValidator dependencyValidator)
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
        var dependency = await dependencyValidator.DiagnoseAsync(version.GetMetadata(), cancellationToken);
        return SysAiSkillHandlers.ToVersionDetail(skill, version, latest is null || latest.Id == version.Id,
            activeRefs, dependency);
    }
}
