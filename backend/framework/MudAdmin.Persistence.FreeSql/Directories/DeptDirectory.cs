using FreeSql;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.Directories;

/// <summary>
/// 系统目录的部门类读取：部门树/分页、名称与启用 ID 回填、祖先链回溯与负责人解析。
/// 逻辑删除由 del_flag 全局过滤器自动排除。
/// </summary>
public sealed class DeptDirectory(IFreeSql fsql, ICurrentUser currentUser, IDataScopeService dataScope)
{
    public async Task<IReadOnlyList<DirectoryDept>> GetDeptsAsync(CancellationToken ct = default)
    {
        var rows = await fsql.Select<SysDept>()
            .OrderBy(a => a.ParentId)
            .OrderBy(a => a.OrderNum)
            .ToListAsync(a => new DirectoryDept(a.DeptId, a.ParentId, a.DeptName, a.OrderNum), ct);
        return rows;
    }

    public async Task<IReadOnlyList<DirectoryDept>> GetScopedDeptsAsync(string? permissionKey = null,
        CancellationToken ct = default)
    {
        // 复用 sys_dept 列表的数据权限拦截（docs/需求说明-01-系统基础设施.md）：只声明部门列，
        // 因此"仅本人"类范围退化为 1=0（使用者看不到他人部门，符合预期）。
        var select = fsql.Select<SysDept>()
            .Where(a => a.Status == SystemConstants.Normal)
            .OrderBy(a => a.ParentId)
            .OrderBy(a => a.OrderNum);
        select = await select.ApplyDeptDataPermissionAsync(currentUser, dataScope, a => a.DeptId,
            permissionKey, ct);
        return await select.ToListAsync(a => new DirectoryDept(a.DeptId, a.ParentId, a.DeptName, a.OrderNum), ct);
    }

    public async Task<IReadOnlyList<long>> GetEnabledDeptIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var idArray = ids.Normalize();
        if (idArray.Length == 0)
        {
            return [];
        }

        var rows = await fsql.Select<SysDept>()
            .Where(a => idArray.Contains(a.DeptId) && a.Status == SystemConstants.Normal)
            .ToListAsync(a => a.DeptId, ct);
        return rows.Distinct().ToArray();
    }

    public async Task<IReadOnlyDictionary<long, string>> GetDeptNamesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var idArray = ids.Normalize();
        if (idArray.Length == 0)
        {
            return new Dictionary<long, string>();
        }

        var rows = await fsql.Select<SysDept>()
            .Where(a => idArray.Contains(a.DeptId))
            .ToListAsync(a => new { a.DeptId, a.DeptName }, ct);
        return rows.ToDictionary(row => row.DeptId, row => row.DeptName);
    }

    public async Task<IReadOnlyList<long>> GetDeptChainAsync(long deptId, CancellationToken ct = default)
    {
        if (deptId <= 0)
        {
            return [];
        }

        var chain = new List<long>();
        var seen = new HashSet<long>();
        var cursor = deptId;
        // 既有脏环时按已访问集合截断，避免解析器死循环
        while (cursor > 0 && seen.Add(cursor))
        {
            var dept = await fsql.Select<SysDept>().Where(a => a.DeptId == cursor)
                .FirstAsync(a => new { a.DeptId, a.ParentId }, ct);
            if (dept is null)
            {
                break;
            }
            chain.Add(dept.DeptId);
            cursor = dept.ParentId;
        }
        return chain;
    }

    public async Task<IReadOnlyList<long>> GetDeptLeaderIdsAsync(IReadOnlyCollection<long> deptIds,
        CancellationToken ct = default)
    {
        var idArray = deptIds.Normalize();
        if (idArray.Length == 0)
        {
            return [];
        }

        var rows = await fsql.Select<SysDept>()
            .Where(a => idArray.Contains(a.DeptId) && a.Leader != null)
            .ToListAsync(a => new { a.DeptId, a.Leader }, ct);
        var byDept = rows.Where(row => row.Leader is > 0)
            .ToDictionary(row => row.DeptId, row => row.Leader!.Value);
        // 保持调用方传入的层级顺序（level:dept 的 1..N 语义依赖顺序）
        return idArray.Where(byDept.ContainsKey).Select(id => byDept[id]).Distinct().ToArray();
    }

    public long? GetDeptLeaderId(long deptId)
        => fsql.Select<SysDept>()
            .Where(a => a.DeptId == deptId)
            .First(a => a.Leader);
}
