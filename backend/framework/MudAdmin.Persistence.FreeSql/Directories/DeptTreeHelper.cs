using System.Globalization;

using FreeSql;

using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Directories;

/// <summary>
/// 部门树算法共享件：自身 + 后代展开、祖先链解析、子树集合计算。
/// 统一 sys_user / sys_post / sys_dept / 目录查询的部门口径（find_in_set 语义），消除各读模型各写一套祖先链解析。
/// </summary>
internal static class DeptTreeHelper
{
    /// <summary>取部门自身 + 全部后代 id（find_in_set 语义的精确实现）</summary>
    public static async Task<long[]> GetSelfAndChildIdsAsync(IFreeSql fsql, long deptId, CancellationToken ct)
    {
        var token = deptId.ToString(CultureInfo.CurrentCulture);
        var rows = await fsql.Select<SysDept>()
            .Where(a => a.DeptId == deptId || a.Ancestors!.Contains(token))
            .ToListAsync(a => new { a.DeptId, a.Ancestors }, ct);

        var ids = new List<long> { deptId };
        foreach (var row in rows)
        {
            if (row.DeptId != deptId && SysDept.ParseAncestors(row.Ancestors).Contains(deptId))
            {
                ids.Add(row.DeptId);
            }
        }
        return ids.Distinct().ToArray();
    }

    /// <summary>祖先链（逗号分隔，含根到父）是否包含指定部门</summary>
    public static bool IsDescendant(string? ancestors, string token)
        => !string.IsNullOrEmpty(ancestors)
           && ancestors.Split(',', StringSplitOptions.RemoveEmptyEntries).Contains(token);

    /// <summary>
    /// 在已加载的部门祖先链上展开某部门的后代集合（含自身）。
    /// 供子树计数复用，避免逐部门回查数据库。
    /// </summary>
    public static IReadOnlySet<long> ResolveSubtreeIds(
        IReadOnlyCollection<(long DeptId, string? Ancestors)> depts, long deptId)
    {
        var token = deptId.ToString(CultureInfo.CurrentCulture);
        var subtree = new HashSet<long> { deptId };
        foreach (var (id, ancestors) in depts)
        {
            if (id != deptId && IsDescendant(ancestors, token))
            {
                subtree.Add(id);
            }
        }
        return subtree;
    }
}
