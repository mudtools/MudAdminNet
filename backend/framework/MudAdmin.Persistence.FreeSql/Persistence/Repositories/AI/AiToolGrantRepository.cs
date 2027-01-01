using MudAdmin.Application.AI.Ports;
using MudAdmin.Domain.AI;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// AI 工具授权存储（sys_ai_tool_authorization；docs/需求说明-05-AI.md）：
/// 授权按角色聚合，默认拒绝；<see cref="ReplaceAsync"/> 只做 SQL，不自行开启事务，
/// 由调用方写命令的默认事务管道保证"删除 + 插入"原子。
/// </summary>
public sealed class AiToolGrantRepository(IFreeSql fsql) : IAiToolGrantProvider
{
    /// <summary>批量插入分批上限（单批过大会触发参数上限）</summary>
    private const int InsertBatchSize = 500;

    public async Task<IReadOnlySet<string>> GetGrantedToolKeysAsync(IReadOnlyCollection<long> roleIds,
        CancellationToken ct = default)
    {
        if (roleIds.Count == 0)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        var rows = await fsql.Select<SysAiToolGrant>()
            .Where(grant => roleIds.Contains(grant.RoleId))
            .ToListAsync(ct);
        return rows
            .Select(row => row.ToolKey)
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .ToHashSet(StringComparer.Ordinal);
    }

    public async Task<IReadOnlyList<AiToolGrantEntry>> ListAsync(CancellationToken ct = default)
    {
        var rows = await fsql.Select<SysAiToolGrant>().ToListAsync(ct);
        return rows
            .Select(row => new AiToolGrantEntry(row.ToolKey, row.RoleId))
            .ToList();
    }

    public async Task ReplaceAsync(string toolKey, IReadOnlyCollection<long> roleIds, CancellationToken ct = default)
    {
        var normalized = SysAiToolGrant.NormalizeToolKey(toolKey);

        await fsql.Delete<SysAiToolGrant>()
            .Where(grant => grant.ToolKey == normalized)
            .ExecuteAffrowsAsync(ct);

        var roleIdList = roleIds.Where(roleId => roleId > 0).Distinct().ToList();
        if (roleIdList.Count == 0)
        {
            return;
        }

        // 主键留 0：由 AuditAop 在插入时统一分配雪花 ID
        var entities = roleIdList.Select(roleId => SysAiToolGrant.Create(normalized, roleId, 0)).ToList();
        await fsql.Insert(entities).ExecuteAffrowsAsync(ct);
    }

    public async Task<AiToolGrantDeltaSummary> ApplyDeltasAsync(
        IReadOnlyCollection<AiToolGrantDelta> deltas, CancellationToken ct = default)
    {
        if (deltas.Count == 0)
        {
            return new AiToolGrantDeltaSummary(0, 0, 0);
        }

        var toolKeys = deltas.Select(delta => delta.ToolKey).Distinct(StringComparer.Ordinal).ToArray();
        var existingRows = await fsql.Select<SysAiToolGrant>()
            .Where(grant => toolKeys.Contains(grant.ToolKey))
            .ToListAsync(ct);
        var existingByTool = existingRows
            .GroupBy(row => row.ToolKey, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group.Select(row => row.RoleId).ToHashSet(),
                StringComparer.Ordinal);

        var inserts = new List<SysAiToolGrant>();
        var changedToolCount = 0;
        var removedCount = 0;
        foreach (var delta in deltas)
        {
            if (!existingByTool.TryGetValue(delta.ToolKey, out var existing))
            {
                existing = [];
                existingByTool[delta.ToolKey] = existing;
            }

            var removeSet = delta.RemoveRoleIds.ToHashSet();
            var toRemove = removeSet.Where(existing.Contains).ToArray();
            var toInsert = delta.AddRoleIds.Where(roleId => !existing.Contains(roleId)).Distinct().ToArray();
            if (toRemove.Length == 0 && toInsert.Length == 0)
            {
                continue;
            }

            changedToolCount++;
            removedCount += toRemove.Length;
            if (toRemove.Length > 0)
            {
                // 同一工作单元不支持并发 SQL：删除与插入均严格串行 await
                await fsql.Delete<SysAiToolGrant>()
                    .Where(grant => grant.ToolKey == delta.ToolKey && toRemove.Contains(grant.RoleId))
                    .ExecuteAffrowsAsync(ct);
            }

            foreach (var roleId in toInsert)
            {
                existing.Add(roleId);
                // 主键留 0：由 AuditAop 在插入时统一分配雪花 ID
                inserts.Add(SysAiToolGrant.Create(delta.ToolKey, roleId, 0));
            }
        }

        for (var offset = 0; offset < inserts.Count; offset += InsertBatchSize)
        {
            var batch = inserts.Skip(offset).Take(InsertBatchSize).ToList();
            await fsql.Insert(batch).ExecuteAffrowsAsync(ct);
        }

        return new AiToolGrantDeltaSummary(changedToolCount, inserts.Count, removedCount);
    }
}
