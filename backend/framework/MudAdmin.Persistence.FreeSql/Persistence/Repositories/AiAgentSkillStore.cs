using FreeSql;

using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 技能包引用存储；复合主键即唯一约束，写操作复用调用方事务。
/// 绑定时按技能包当前版本冻结 <see cref="AgentSkillRef.SkillVersion"/>（发布快照语义）。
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
            .ToListAsync(a => new AiAgentSkillBinding(a.SkillPackageId, a.SkillVersion), ct);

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
                    .Select(row => new AiAgentSkillBinding(row.SkillPackageId, row.SkillVersion)).ToArray());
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
            var rows = new List<AgentSkillRef>(ids.Length);
            foreach (var id in ids)
            {
                rows.Add(AgentSkillRef.Create(versionId, id, await GetSkillVersionAsync(id, ct)));
            }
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
        var targetsExist = await fsql.Select<SysAiSkillPackage>()
            .Where(a => source.Select(binding => binding.SkillPackageId).Contains(a.Id) && a.DelFlag == "0")
            .ToListAsync(a => a.Id, ct);
        foreach (var binding in source)
        {
            if (!targetsExist.Contains(binding.SkillPackageId))
            {
                throw new DomainException($"技能包 #{binding.SkillPackageId} 不存在或已删除，无法复制引用");
            }
        }

        await fsql.Delete<AgentSkillRef>().Where(a => a.AgentVersionId == targetVersionId)
            .ExecuteAffrowsAsync(ct);
        if (source.Count > 0)
        {
            await fsql.Insert(source.Select(binding =>
                    AgentSkillRef.Create(targetVersionId, binding.SkillPackageId, binding.SkillVersion)).ToList())
                .ExecuteAffrowsAsync(ct);
        }
    }

    public Task<bool> HasReferencesAsync(long skillPackageId, CancellationToken ct = default)
        => fsql.Select<AgentSkillRef>().Where(a => a.SkillPackageId == skillPackageId).AnyAsync(ct);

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

        foreach (var skillPackageId in skillPackageIds)
        {
            var exists = await fsql.Select<SysAiSkillPackage>()
                .Where(a => a.Id == skillPackageId && a.DelFlag == "0")
                .AnyAsync(ct);
            if (!exists)
            {
                throw new DomainException($"技能包 #{skillPackageId} 不存在或已删除，无法保存引用");
            }
        }
    }

    private async Task<int> GetSkillVersionAsync(long skillPackageId, CancellationToken ct)
    {
        var version = await fsql.Select<SysAiSkillPackage>()
            .Where(a => a.Id == skillPackageId && a.DelFlag == "0")
            .FirstAsync(a => a.Version, ct);
        return version;
    }
}
