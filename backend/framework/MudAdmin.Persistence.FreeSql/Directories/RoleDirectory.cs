using FreeSql;

using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.Directories;

/// <summary>
/// 系统目录的角色类读取：角色分页与名称/启用 ID 回填。
/// 逻辑删除由 del_flag 全局过滤器自动排除。
/// </summary>
public sealed class RoleDirectory(IFreeSql fsql)
{
    public async Task<DirectoryPage> ListRolesAsync(string? code, string? name, int pageNum, int pageSize,
        CancellationToken ct = default)
    {
        var select = fsql.Select<SysRole>()
            .WhereIf(!string.IsNullOrWhiteSpace(code), a => a.RoleKey.Contains(code!))
            .WhereIf(!string.IsNullOrWhiteSpace(name), a => a.RoleName.Contains(name!));

        var total = await select.CountAsync(ct);
        var items = await select.OrderBy(a => a.RoleSort)
            .Skip(Math.Max(pageNum - 1, 0) * pageSize)
            .Take(pageSize)
            .ToListAsync(a => new DirectoryItem(a.RoleId, a.RoleKey, a.RoleName, null, a.CreateTime), ct);
        return new DirectoryPage(total, items);
    }

    public async Task<DirectoryPage> ListEnabledRolesAsync(string? keyword, int pageNum, int pageSize,
        CancellationToken ct = default)
    {
        var normalizedPage = Math.Max(pageNum, 1);
        var normalizedSize = Math.Clamp(pageSize, 1, 100);
        var term = keyword?.Trim();
        var select = fsql.Select<SysRole>()
            .Where(a => a.Status == SystemConstants.Normal)
            .WhereIf(!string.IsNullOrEmpty(term),
                a => (a.RoleName.Contains(term!) || a.RoleKey.Contains(term!)));

        var total = await select.CountAsync(ct);
        var items = await select.OrderBy(a => a.RoleSort)
            .OrderBy(a => a.RoleId)
            .Skip((normalizedPage - 1) * normalizedSize)
            .Take(normalizedSize)
            .ToListAsync(a => new DirectoryItem(a.RoleId, a.RoleKey, a.RoleName, null, a.CreateTime), ct);
        return new DirectoryPage(total, items);
    }

    public async Task<IReadOnlyList<long>> GetEnabledRoleIdsAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var idArray = ids.Normalize();
        if (idArray.Length == 0)
        {
            return [];
        }

        var rows = await fsql.Select<SysRole>()
            .Where(a => idArray.Contains(a.RoleId) && a.Status == SystemConstants.Normal)
            .ToListAsync(a => a.RoleId, ct);
        return rows.Distinct().ToArray();
    }

    public async Task<IReadOnlyDictionary<long, string>> GetRoleNamesAsync(IReadOnlyCollection<long> ids,
        CancellationToken ct = default)
    {
        var idArray = ids.Normalize();
        if (idArray.Length == 0)
        {
            return new Dictionary<long, string>();
        }

        var rows = await fsql.Select<SysRole>()
            .Where(a => idArray.Contains(a.RoleId))
            .ToListAsync(a => new { a.RoleId, a.RoleName }, ct);
        return rows.ToDictionary(row => row.RoleId, row => row.RoleName);
    }
}
