using FreeSql;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;

using MudAdmin.Application.AI.Ports;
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

/// <summary>
/// 技能效果指标读模型：按 [begin, end) 统计装载 / 会话 / 引导工具调用 / 裁剪四类计数。
/// 事件表只追加，聚合走 (skill_id, create_time) 索引。
/// </summary>
public sealed class GetSysAiSkillMetricsQueryHandler(IFreeSql fsql)
    : IQueryHandler<GetAiSkillMetricsQuery, AiSkillMetricsVo>
{
    public async ValueTask<AiSkillMetricsVo> Handle(GetAiSkillMetricsQuery query,
        CancellationToken cancellationToken)
    {
        // FreeSql 的 ISelect 是可变构建器：每次查询必须新建，复用会叠加谓词把四类事件互相污染
        ISelect<SysAiSkillEvent> Query() => fsql.Select<SysAiSkillEvent>()
            .Where(a => a.SkillId == query.SkillId)
            .WhereIf(query.BeginTime.HasValue, a => a.CreateTime >= query.BeginTime)
            .WhereIf(query.EndTime.HasValue, a => a.CreateTime < query.EndTime);

        // 会话数按去重后的会话标识统计；非对话场景（预览 / 后台装配）无会话，不计入。
        // 计数走 COUNT(*)，FreeSql 返回 long，显式收敛为 int（技能页指标不会溢出）。
        var sessionIds = (await Query()
            .Where(a => a.EventType == SysAiSkillEvent.TypeLoad && a.SessionId != null)
            .ToListAsync(a => a.SessionId, cancellationToken)).Distinct(StringComparer.Ordinal).Count();
        return new AiSkillMetricsVo(
            query.SkillId,
            ToInt(await Query().Where(a => a.EventType == SysAiSkillEvent.TypeLoad)
                .CountAsync(cancellationToken)),
            sessionIds,
            ToInt(await Query().Where(a => a.EventType == SysAiSkillEvent.TypeGuidedTool)
                .CountAsync(cancellationToken)),
            ToInt(await Query().Where(a => a.EventType == SysAiSkillEvent.TypeTrimmed)
                .CountAsync(cancellationToken)));
    }

    private static int ToInt(long value) => value > int.MaxValue ? int.MaxValue : (int)value;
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
