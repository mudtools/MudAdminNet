using MudAdmin.Application.Ai.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// AI 工具授权存储（sys_ai_tool_grant；docs/ai-assistant-remediation-plan.md ADR-13）：
/// 授权按角色聚合，默认拒绝；<see cref="ReplaceAsync"/> 只做 SQL，不自行开启事务，
/// 由调用方的 <c>ITransactionalCommand</c> 管道保证"删除 + 插入"原子。
/// </summary>
public sealed class AiToolGrantRepository(IFreeSql fsql) : IAiToolGrantProvider
{
    public async Task<IReadOnlySet<string>> GetGrantedToolNamesAsync(IReadOnlyCollection<long> roleIds,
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
            .Select(row => row.ToolName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToHashSet(StringComparer.Ordinal);
    }

    public async Task<IReadOnlyList<AiToolGrantEntry>> ListAsync(CancellationToken ct = default)
    {
        var rows = await fsql.Select<SysAiToolGrant>().ToListAsync(ct);
        return rows
            .Select(row => new AiToolGrantEntry(row.ToolName, row.RoleId))
            .ToList();
    }

    public async Task ReplaceAsync(string toolName, IReadOnlyCollection<long> roleIds, CancellationToken ct = default)
    {
        var normalized = SysAiToolGrant.Normalize(toolName);

        await fsql.Delete<SysAiToolGrant>()
            .Where(grant => grant.ToolName == normalized)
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
}
