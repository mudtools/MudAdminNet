using FreeSql;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 用户读侧实现（当前只服务部门/岗位模块的前置校验）：
/// 部门下是否有用户（源 checkDeptExistUser）、岗位已分配用户数（源 countUserPostById）。
/// </summary>
public sealed class SysUserReader(IFreeSql fsql) : ISysUserReader
{
    public async Task<bool> ExistsInDeptAsync(long deptId, CancellationToken ct = default)
    {
        // 部门下是否有用户按完整归属判定（含兼职），否则删除部门会留下悬空关联
        var select = fsql.Select<SysUserDept>();
        return await select.Where(a => a.DeptId == deptId).AnyAsync(ct);
    }

    public async Task<long> CountByPostAsync(long postId, CancellationToken ct = default)
    {
        var select = fsql.Select<SysUserPost>();
        return await select.Where(a => a.PostId == postId).CountAsync(ct);
    }

    public async Task<long> CountByRoleAsync(long roleId, CancellationToken ct = default)
    {
        var select = fsql.Select<SysUserRole>();
        return await select.Where(a => a.RoleId == roleId).CountAsync(ct);
    }

    public async Task<IReadOnlyList<long>> GetUserIdsByRoleAsync(long roleId, CancellationToken ct = default)
    {
        var select = fsql.Select<SysUserRole>();
        return await select.Where(a => a.RoleId == roleId).Distinct().ToListAsync(a => a.UserId, ct);
    }
}
