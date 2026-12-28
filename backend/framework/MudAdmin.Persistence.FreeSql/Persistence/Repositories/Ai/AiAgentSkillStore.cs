using FreeSql;

using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.AI;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

using MudAdmin.Application.Ai.Ports;
namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 技能版本引用存储；复合主键即唯一约束，写操作复用调用方事务。
/// 引用指向具体技能版本行（<see cref="AgentSkillRef.SkillVersionId"/>），发布快照语义由「行不可变」保证。
/// </summary>
public sealed class AiAgentSkillStore(IFreeSql fsql) : IAiAgentSkillStore
{
    public Task EnsureSchemaAsync(CancellationToken ct = default)
    {
        fsql.CodeFirst.SyncStructure<AgentSkillRef>();
        return Task.CompletedTask;
    }

    public async Task<IReadOnlyList<AiAgentSkillBinding>> GetBindingsAsync(long versionId,
        CancellationToken ct = default)
        => await fsql.Select<AgentSkillRef>()
            .Where(a => a.AgentVersionId == versionId)
            .OrderBy(a => a.SkillVersionId)
            .ToListAsync(a => new AiAgentSkillBinding(a.SkillVersionId), ct);

    public async Task<IReadOnlyDictionary<long, IReadOnlyList<AiAgentSkillBinding>>> GetBindingsByVersionsAsync(
        IReadOnlyCollection<long> versionIds, CancellationToken ct = default)
    {
        var ids = versionIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return new Dictionary<long, IReadOnlyList<AiAgentSkillBinding>>();
        }
        var rows = await fsql.Select<AgentSkillRef>()
            .Where(a => ids.Contains(a.AgentVersionId))
            .OrderBy(a => a.AgentVersionId).OrderBy(a => a.SkillVersionId)
            .ToListAsync(ct);
        return rows.GroupBy(a => a.AgentVersionId)
            .ToDictionary(group => group.Key,
                group => (IReadOnlyList<AiAgentSkillBinding>)group
                    .Select(row => new AiAgentSkillBinding(row.SkillVersionId)).ToArray());
    }

    public async Task ReplaceRefsAsync(long versionId, IEnumerable<long> skillVersionIds,
        CancellationToken ct = default)
    {
        var ids = skillVersionIds.Where(id => id > 0).Distinct().Order().ToArray();
        await EnsureDraftAndTargetsAsync(versionId, ids, ct);
        await fsql.Delete<AgentSkillRef>().Where(a => a.AgentVersionId == versionId)
            .ExecuteAffrowsAsync(ct);
        if (ids.Length > 0)
        {
            var rows = ids.Select(id => AgentSkillRef.Create(versionId, id)).ToList();
            await fsql.Insert(rows).ExecuteAffrowsAsync(ct);
        }
    }

    public async Task CopyRefsAsync(long sourceVersionId, long targetVersionId, CancellationToken ct = default)
    {
        var versions = await fsql.Select<SysAiAgentVersion>()
            .Where(a => a.Id == sourceVersionId || a.Id == targetVersionId)
            .ToListAsync(a => a.Id, ct);
        if (!versions.Contains(sourceVersionId) || !versions.Contains(targetVersionId))
        {
            throw new DomainException("智能体版本不存在，无法复制技能引用");
        }

        var targetIsDraft = await fsql.Select<SysAiAgentVersion>()
            .Where(a => a.Id == targetVersionId && a.Status == SysAiAgentVersion.Draft)
            .AnyAsync(ct);
        if (!targetIsDraft)
        {
            throw new DomainException("只有草稿版本可以修改技能引用");
        }

        var source = await GetBindingsAsync(sourceVersionId, ct);
        var sourceIds = source.Select(binding => binding.SkillVersionId).ToArray();
        var targets = sourceIds.Length == 0
            ? []
            : await fsql.Select<SysAiSkillVersion>()
                .Where(a => sourceIds.Contains(a.Id) && a.DelFlag == "0")
                .ToListAsync(ct);
        SysAiSkillVersion.EnsureSingleVersionPerSkill(targets);
        var targetMap = targets.ToDictionary(target => target.Id);
        var skillIds = targets.Select(target => target.SkillId).Distinct().ToArray();
        var skills = skillIds.Length == 0
            ? []
            : await fsql.Select<SysAiSkill>()
                .Where(a => skillIds.Contains(a.Id))
                .ToListAsync(ct);
        var skillMap = skills.ToDictionary(skill => skill.Id);
        foreach (var binding in source)
        {
            if (!targetMap.TryGetValue(binding.SkillVersionId, out var target))
            {
                throw new DomainException($"技能版本 #{binding.SkillVersionId} 不存在或已删除，无法复制引用");
            }
            if (!skillMap.TryGetValue(target.SkillId, out var skill) || !skill.IsEnabled)
            {
                throw new DomainException($"技能版本 #{binding.SkillVersionId} 所属技能不存在或已停用，无法复制引用");
            }
        }

        await fsql.Delete<AgentSkillRef>().Where(a => a.AgentVersionId == targetVersionId)
            .ExecuteAffrowsAsync(ct);
        if (source.Count > 0)
        {
            await fsql.Insert(source.Select(binding =>
                    AgentSkillRef.Create(targetVersionId, binding.SkillVersionId)).ToList())
                .ExecuteAffrowsAsync(ct);
        }
    }

    public async Task<int> CountActiveReferencesAsync(long skillVersionId, CancellationToken ct = default)
    {
        var versionIds = await fsql.Select<AgentSkillRef>()
            .Where(a => a.SkillVersionId == skillVersionId)
            .ToListAsync(a => a.AgentVersionId, ct);
        if (versionIds.Count == 0)
        {
            return 0;
        }
        return (int)await fsql.Select<SysAiAgentVersion>()
            .Where(v => versionIds.Contains(v.Id)
                        && (v.Status == SysAiAgentVersion.Draft || v.Status == SysAiAgentVersion.Published))
            .CountAsync(ct);
    }

    public Task<IReadOnlyList<AiSkillReferenceItem>> ListReferencesAsync(long skillVersionId,
        CancellationToken ct = default)
        => ListReferencesBySkillVersionIdsAsync([skillVersionId], ct);

    public async Task<IReadOnlyList<AiSkillReferenceItem>> ListReferencesBySkillVersionIdsAsync(
        IReadOnlyCollection<long> skillVersionIds, CancellationToken ct = default)
        => await QueryReferencesAsync(skillVersionIds, activeOnly: false, ct);

    public async Task<IReadOnlyList<AiSkillReferenceItem>> ListActiveReferencesBySkillVersionIdsAsync(
        IReadOnlyCollection<long> skillVersionIds, CancellationToken ct = default)
        => await QueryReferencesAsync(skillVersionIds, activeOnly: true, ct);

    private async Task<IReadOnlyList<AiSkillReferenceItem>> QueryReferencesAsync(
        IReadOnlyCollection<long> skillVersionIds, bool activeOnly, CancellationToken ct)
    {
        var ids = skillVersionIds.Where(id => id > 0).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        var refs = await fsql.Select<AgentSkillRef>()
            .Where(a => ids.Contains(a.SkillVersionId))
            .ToListAsync(ct);
        var versionIds = refs.Select(reference => reference.AgentVersionId).Distinct().ToArray();
        if (versionIds.Length == 0)
        {
            return [];
        }

        var versions = await fsql.Select<SysAiAgentVersion>()
            .Where(v => versionIds.Contains(v.Id))
            .ToListAsync(ct);
        if (activeOnly)
        {
            versions = versions
                .Where(v => v.Status is SysAiAgentVersion.Draft or SysAiAgentVersion.Published)
                .ToList();
        }
        var agentIds = versions.Select(v => v.AgentId).Distinct().ToArray();
        var agents = agentIds.Length == 0
            ? []
            : await fsql.Select<SysAiAgent>()
                .Where(a => agentIds.Contains(a.Id))
                .ToListAsync(a => new { a.Id, a.Name, a.AgentKey }, ct);
        var agentMap = agents.ToDictionary(a => a.Id);
        var skillVersions = await fsql.Select<SysAiSkillVersion>()
            .Where(v => ids.Contains(v.Id))
            .ToListAsync(ct);
        var skillVersionMap = skillVersions.ToDictionary(v => v.Id, v => v.VersionNo);
        var versionMap = versions.ToDictionary(v => v.Id);

        var result = new List<AiSkillReferenceItem>();
        foreach (var reference in refs)
        {
            if (!versionMap.TryGetValue(reference.AgentVersionId, out var version))
            {
                continue;
            }
            agentMap.TryGetValue(version.AgentId, out var agent);
            result.Add(new AiSkillReferenceItem(
                version.AgentId,
                agent?.Name ?? $"#{version.AgentId}",
                agent?.AgentKey,
                version.Id,
                version.VersionNo,
                version.Status,
                reference.SkillVersionId,
                skillVersionMap.GetValueOrDefault(reference.SkillVersionId)));
        }
        return result
            .OrderBy(item => item.AgentId)
            .ThenBy(item => item.VersionNo)
            .ThenBy(item => item.SkillVersionId)
            .ToList();
    }

    private async Task EnsureDraftAndTargetsAsync(long versionId, long[] skillVersionIds,
        CancellationToken ct)
    {
        var isDraft = await fsql.Select<SysAiAgentVersion>()
            .Where(a => a.Id == versionId && a.Status == SysAiAgentVersion.Draft)
            .AnyAsync(ct);
        if (!isDraft)
        {
            throw new DomainException("只有草稿版本可以修改技能引用");
        }

        if (skillVersionIds.Length == 0)
        {
            return;
        }

        var targets = await fsql.Select<SysAiSkillVersion>()
            .Where(a => skillVersionIds.Contains(a.Id) && a.DelFlag == "0")
            .ToListAsync(ct);
        SysAiSkillVersion.EnsureSingleVersionPerSkill(targets);
        var targetMap = targets.ToDictionary(target => target.Id);
        var skillIds = targets.Select(target => target.SkillId).Distinct().ToArray();
        var skills = await fsql.Select<SysAiSkill>()
            .Where(a => skillIds.Contains(a.Id))
            .ToListAsync(ct);
        var skillMap = skills.ToDictionary(skill => skill.Id);

        foreach (var skillVersionId in skillVersionIds)
        {
            if (!targetMap.TryGetValue(skillVersionId, out var target))
            {
                throw new DomainException(
                    $"技能版本 #{skillVersionId} 不存在、已删除或所属技能已删除，无法保存引用");
            }
            if (!skillMap.TryGetValue(target.SkillId, out var skill))
            {
                throw new DomainException(
                    $"技能版本 #{skillVersionId} 所属技能不存在或已删除，无法保存引用");
            }
            if (!skill.IsEnabled)
            {
                throw new DomainException($"技能 {skill.Name} 已停用，无法绑定");
            }
        }
    }
}
