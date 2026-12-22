using FreeSql;
using MudAdmin.Api.Contracts.Context;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Querying;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>用户读侧共享查询（详情/授权回显/角色用户列表复用）</summary>
internal static class UserQueries
{
    public static IReadOnlyList<long> ParseIds(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var list = new List<long>();
        foreach (var item in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (long.TryParse(item, out var id) && id > 0)
            {
                list.Add(id);
            }
        }
        return list;
    }

    public static async Task<SysUserVo?> LoadUserVoAsync(IFreeSql fsql, long userId, CancellationToken cancellationToken)
        => await fsql.Select<SysUser>()
            .Where(a => a.UserId == userId)
            .FirstAsync(SysUserProjection.ToVo, cancellationToken);

    public static async Task<IReadOnlyList<long>> LoadRoleIdsAsync(IFreeSql fsql, long userId, CancellationToken cancellationToken)
        => await fsql.Select<SysUserRole>().Where(a => a.UserId == userId).ToListAsync(a => a.RoleId, cancellationToken);

    public static async Task<IReadOnlyList<long>> LoadPostIdsAsync(IFreeSql fsql, long userId, CancellationToken cancellationToken)
        => await fsql.Select<SysUserPost>().Where(a => a.UserId == userId).ToListAsync(a => a.PostId, cancellationToken);

    /// <summary>用户已授角色（源 selectRolesByUserId：无数据权限过滤，不筛角色状态）</summary>
    public static async Task<List<SysRoleVo>> LoadRolesByUserAsync(IFreeSql fsql, long userId,
        CancellationToken cancellationToken)
    {
        var roleIds = await LoadRoleIdsAsync(fsql, userId, cancellationToken);
        if (roleIds.Count == 0)
        {
            return [];
        }

        var entities = await fsql.Select<SysRole>()
            .Where(a => roleIds.Contains(a.RoleId))
            .OrderBy(a => a.RoleSort)
            .ToListAsync(cancellationToken);
        return entities.Select(ToRoleVo).ToList();
    }

    /// <summary>全部正常角色（源 selectRoleList(status=正常)；非超管目标剔除超管角色）</summary>
    public static async Task<List<SysRoleVo>> LoadAllRolesAsync(ReadScope scope, long targetUserId,
        CancellationToken cancellationToken)
    {
        var select = scope.Fsql.Select<SysRole>().Where(a => a.Status == SystemConstants.Normal);
        select = await select.ApplyDataPermissionAsync(scope.CurrentUser, scope.DataScope,
            a => a.CreateDept, a => a.CreateBy, "system:role:list", cancellationToken);

        var entities = await select.OrderBy(a => a.RoleSort).OrderBy(a => a.CreateTime).ToListAsync(cancellationToken);
        var roles = entities.Select(ToRoleVo).ToList();

        return FilterGrantableRoles(roles, targetUserId == SystemConstants.SuperAdminUserId);
    }

    /// <summary>
    /// 可授予角色口径：仅超管主体可见/可授超管角色，其余一律剔除。
    /// optionselect（按当前用户）与授权回显（按目标用户）共用同一份判定。
    /// </summary>
    public static List<SysRoleVo> FilterGrantableRoles(List<SysRoleVo> roles, bool canGrantSuperAdmin)
        => canGrantSuperAdmin ? roles : roles.Where(r => !r.SuperAdmin).ToList();

    /// <summary>角色用户分页（已分配/未分配共用；限定模式由 <see cref="UserRestrictMode"/> 显式表达）</summary>
    public static async Task<PageResult<SysUserVo>> PageAssignedAsync(ReadScope scope, UserPageCriteria criteria,
        CancellationToken cancellationToken)
    {
        var select = await SysUserFilterAssembler.ApplyAsync(scope, criteria, cancellationToken);

        var pageRequest = PageRequest.Of(criteria.Page ?? new PageQuery());
        var total = await select.CountAsync(cancellationToken);

        var rows = await select.OrderBy(a => a.UserId)
            .Page(pageRequest.PageNum, pageRequest.PageSize)
            .ToListAsync(SysUserProjection.ToVo, cancellationToken);

        return PageResult.Build(rows, total);
    }

    private static SysRoleVo ToRoleVo(SysRole a) => new()
    {
        RoleId = a.RoleId,
        RoleName = a.RoleName,
        RoleKey = a.RoleKey,
        RoleSort = a.RoleSort,
        DataScope = a.DataScope,
        MenuCheckStrictly = a.MenuCheckStrictly,
        DeptCheckStrictly = a.DeptCheckStrictly,
        Status = a.Status,
        Remark = a.Remark,
        CreateTime = a.CreateTime
    };
}
