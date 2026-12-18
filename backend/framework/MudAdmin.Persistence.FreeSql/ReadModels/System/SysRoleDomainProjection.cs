using FreeSql;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 角色"已授权端"投影（docs/需求说明-02-组织机构权限架构.md）：
/// 单次聚合查询按 roleId 分组，避免逐行查询造成 N+1。域真相源为 sys_menu.domain。
/// </summary>
internal static class SysRoleDomainProjection
{
    public static async Task FillAsync(IFreeSql fsql, IReadOnlyList<SysRoleVo> rows, CancellationToken ct)
    {
        if (rows.Count == 0)
        {
            return;
        }

        var roleIds = rows.Select(row => row.RoleId).ToArray();
        var links = await fsql.Select<SysRoleMenu, SysMenu>()
            .Where((rm, m) => rm.MenuId == m.MenuId && roleIds.Contains(rm.RoleId))
            .ToListAsync((rm, m) => new { rm.RoleId, m.Domain }, ct);
        if (links.Count == 0)
        {
            return;
        }

        var byRole = links
            .GroupBy(link => link.RoleId)
            .ToDictionary(group => group.Key,
                group => (IReadOnlyList<string>)group.Select(link => link.Domain).Distinct().Order().ToList());
        foreach (var row in rows)
        {
            if (byRole.TryGetValue(row.RoleId, out var domains))
            {
                row.AuthorizedDomains = domains;
            }
        }
    }
}
