using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System.Ports;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 技能包运行时目录：只暴露启用技能包的正文与资源摘要。
/// 对话链路按发布快照冻结的技能版本取正文，版本不一致的引用在此直接缺席（不静默换新版）。
/// </summary>
public sealed class AiSkillPackageCatalog(ISysAiSkillPackageRepository repository) : IAiSkillPackageCatalog
{
    public async Task<IReadOnlyList<AiPublishedSkillPackage>> ListEnabledAsync(CancellationToken ct = default)
        => (await repository.ListEnabledAsync(ct)).Select(ToPublished).ToArray();

    public async Task<IReadOnlyList<AiPublishedSkillPackage>> ListEnabledByIdsAsync(
        IReadOnlyCollection<long> ids, CancellationToken ct = default)
        => (await repository.ListEnabledByIdsAsync(ids, ct)).Select(ToPublished).ToArray();

    public async Task<IReadOnlyList<AiPublishedSkillPackage>> ListEnabledByRefsAsync(
        IReadOnlyCollection<AiSkillPackageRef> refs, CancellationToken ct = default)
        => (await repository.ListEnabledByRefsAsync(refs, ct)).Select(ToPublished).ToArray();

    private static AiPublishedSkillPackage ToPublished(Domain.System.SysAiSkillPackage entity)
        => new(entity.Id, entity.Name, entity.Version, entity.Description, entity.SkillMd,
            entity.GetResources().Select(resource =>
                new AiSkillResourceSummary(resource.Path, resource.Bytes, resource.Summary)).ToArray());
}
