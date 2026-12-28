using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.SharedKernel.Exceptions;

using MudAdmin.Application.Ai.Ports;
namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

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
