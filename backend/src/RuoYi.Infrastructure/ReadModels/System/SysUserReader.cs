using FreeSql;
using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;
using RuoYi.Infrastructure.Persistence;

namespace RuoYi.Infrastructure.ReadModels.System;

/// <summary>
/// 用户读侧实现（当前只服务部门/岗位模块的前置校验）：
/// 部门下是否有用户（源 checkDeptExistUser）、岗位已分配用户数（源 countUserPostById）。
/// </summary>
public sealed class SysUserReader(IFreeSql fsql, DbSession session) : ISysUserReader
{
    public async Task<bool> ExistsInDeptAsync(long deptId, CancellationToken ct = default)
    {
        var select = session.Transaction is null ? fsql.Select<SysUser>() : session.Transaction.Select<SysUser>();
        return await select.Where(a => a.DeptId == deptId).AnyAsync(ct);
    }

    public async Task<long> CountByPostAsync(long postId, CancellationToken ct = default)
    {
        var select = session.Transaction is null
            ? fsql.Select<SysUserPost>()
            : session.Transaction.Select<SysUserPost>();
        return await select.Where(a => a.PostId == postId).CountAsync(ct);
    }

    public async Task<long> CountByRoleAsync(long roleId, CancellationToken ct = default)
    {
        var select = session.Transaction is null
            ? fsql.Select<SysUserRole>()
            : session.Transaction.Select<SysUserRole>();
        return await select.Where(a => a.RoleId == roleId).CountAsync(ct);
    }

    public async Task<IReadOnlyList<long>> GetUserIdsByRoleAsync(long roleId, CancellationToken ct = default)
    {
        var select = session.Transaction is null
            ? fsql.Select<SysUserRole>()
            : session.Transaction.Select<SysUserRole>();
        return await select.Where(a => a.RoleId == roleId).Distinct().ToListAsync(a => a.UserId, ct);
    }
}
