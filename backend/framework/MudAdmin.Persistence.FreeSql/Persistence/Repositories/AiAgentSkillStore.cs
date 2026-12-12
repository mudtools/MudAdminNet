using FreeSql;

using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 技能包引用存储；复合主键即唯一约束，写操作复用调用方事务。
/// 引用指向具体技能版本行（<see cref="AgentSkillRef.SkillPackageId"/>），发布快照语义由「行不可变」保证。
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
            .OrderBy(a => a.SkillPackageId)
            .ToListAsync(a => new AiAgentSkillBinding(a.SkillPackageId), ct);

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
            .OrderBy(a => a.AgentVersionId).OrderBy(a => a.SkillPackageId)
            .ToListAsync(ct);
        return rows.GroupBy(a => a.AgentVersionId)
            .ToDictionary(group => group.Key,
                group => (IReadOnlyList<AiAgentSkillBinding>)group
                    .Select(row => new AiAgentSkillBinding(row.SkillPackageId)).ToArray());
    }

    public async Task ReplaceRefsAsync(long versionId, IEnumerable<long> skillPackageIds,
        CancellationToken ct = default)
    {
        var ids = skillPackageIds.Where(id => id > 0).Distinct().Order().ToArray();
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
            throw new DomainException("智能体版本不存在，无法复制技能包引用");
        }

        // 回滚目标必须是草稿；源可以是已发布/已归档（与子智能体引用同口径）
        var targetIsDraft = await fsql.Select<SysAiAgentVersion>()
            .Where(a => a.Id == targetVersionId && a.Status == SysAiAgentVersion.Draft)
            .AnyAsync(ct);
        if (!targetIsDraft)
        {
            throw new DomainException("只有草稿版本可以修改技能包引用");
        }

        var source = await GetBindingsAsync(sourceVersionId, ct);
        var sourceIds = source.Select(binding => binding.SkillPackageId).ToArray();
        var targets = await fsql.Select<SysAiSkillPackage>()
            .Where(a => sourceIds.Contains(a.Id) && a.DelFlag == "0")
            .ToListAsync(ct);
        SysAiSkillPackage.EnsureSingleVersionPerName(targets);
        foreach (var binding in source)
        {
            if (targets.All(package => package.Id != binding.SkillPackageId))
            {
                throw new DomainException($"技能包 #{binding.SkillPackageId} 不存在或已删除，无法复制引用");
            }
        }

        await fsql.Delete<AgentSkillRef>().Where(a => a.AgentVersionId == targetVersionId)
            .ExecuteAffrowsAsync(ct);
        if (source.Count > 0)
        {
            await fsql.Insert(source.Select(binding =>
                    AgentSkillRef.Create(targetVersionId, binding.SkillPackageId)).ToList())
                .ExecuteAffrowsAsync(ct);
        }
    }

    public async Task<int> CountReferencesAsync(long skillPackageId, CancellationToken ct = default)
        => (int)await fsql.Select<AgentSkillRef>().Where(a => a.SkillPackageId == skillPackageId)
            .CountAsync(ct);

    public Task<IReadOnlyList<AiSkillReferenceItem>> ListReferencesAsync(long skillPackageId,
        CancellationToken ct = default)
        => ListReferencesBySkillIdsAsync([skillPackageId], ct);

    public async Task<IReadOnlyList<AiSkillReferenceItem>> ListReferencesBySkillIdsAsync(
        IReadOnlyCollection<long> skillPackageIds, CancellationToken ct = default)
    {
        var ids = skillPackageIds.Where(id => id > 0).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        var refs = await fsql.Select<AgentSkillRef>()
            .Where(a => ids.Contains(a.SkillPackageId))
            .ToListAsync(a => a.AgentVersionId, ct);
        var versionIds = refs.Distinct().ToArray();
        if (versionIds.Length == 0)
        {
            return [];
        }

        var versions = await fsql.Select<SysAiAgentVersion>()
            .Where(v => versionIds.Contains(v.Id))
            .ToListAsync(ct);
        var agentIds = versions.Select(v => v.AgentId).Distinct().ToArray();
        var agents = await fsql.Select<SysAiAgent>()
            .Where(a => agentIds.Contains(a.Id))
            .ToListAsync(a => new { a.Id, a.Name }, ct);
        var agentNames = agents.ToDictionary(a => a.Id, a => a.Name);

        return versions
            .Select(v => new AiSkillReferenceItem(v.AgentId,
                agentNames.TryGetValue(v.AgentId, out var name) ? name : $"#{v.AgentId}",
                v.VersionNo, v.Status))
            .OrderBy(item => item.AgentId)
            .ThenBy(item => item.VersionNo)
            .ToList();
    }

    private async Task EnsureDraftAndTargetsAsync(long versionId, IReadOnlyList<long> skillPackageIds,
        CancellationToken ct)
    {
        var isDraft = await fsql.Select<SysAiAgentVersion>()
            .Where(a => a.Id == versionId && a.Status == SysAiAgentVersion.Draft)
            .AnyAsync(ct);
        if (!isDraft)
        {
            throw new DomainException("只有草稿版本可以修改技能包引用");
        }

        if (skillPackageIds.Count == 0)
        {
            return;
        }

        // 一次批量读取目标行：既做存在/启用校验，也承载「同一技能只允许一个版本」的绑定不变量
        var targets = await fsql.Select<SysAiSkillPackage>()
            .Where(a => skillPackageIds.Contains(a.Id))
            .ToListAsync(ct);
        SysAiSkillPackage.EnsureSingleVersionPerName(targets);

        foreach (var skillPackageId in skillPackageIds)
        {
            var target = targets.FirstOrDefault(package => package.Id == skillPackageId);
            if (target is null)
            {
                throw new DomainException(
                    $"技能包 #{skillPackageId} 不存在、已删除或已停用，无法保存引用");
            }
            if (!target.IsEnabled)
            {
                throw new DomainException(
                    $"技能包 {target.Name} v{target.Version} 已停用，无法绑定");
            }
        }
    }
}
