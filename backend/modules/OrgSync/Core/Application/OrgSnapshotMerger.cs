using MudAdmin.Modules.OrgSync.Application.Ports;

namespace MudAdmin.Modules.OrgSync.Application;

/// <summary>
/// 快照归并：按外部 id 去重部门与用户，并把同一用户的多个部门归属合并到一条节点。
/// 三方按部门拉取时同一用户会重复出现（飞书按部门、企微 fetch_child、钉钉仅直属），
/// 若不合并会让主部门选择、指纹与绑定统计抖动。
/// </summary>
public static class OrgSnapshotMerger
{
    /// <summary>按外部部门 id 去重，保留首见顺序。</summary>
    public static IReadOnlyList<OrgDeptNode> MergeDepts(IEnumerable<OrgDeptNode> depts)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<OrgDeptNode>();
        foreach (var dept in depts)
        {
            if (dept.ExternalDeptId.Length > 0 && seen.Add(dept.ExternalDeptId))
            {
                result.Add(dept);
            }
        }

        return result;
    }

    /// <summary>
    /// 按外部用户 id 去重并合并部门集合：字段以首见节点为准，主部门取首个非空声明，
    /// 部门归属按出现顺序并集（首见部门在前）。
    /// </summary>
    public static IReadOnlyList<OrgUserNode> MergeUsers(IEnumerable<OrgUserNode> users)
    {
        var order = new List<string>();
        var merged = new Dictionary<string, OrgUserNode>(StringComparer.Ordinal);
        var deptSets = new Dictionary<string, List<string>>(StringComparer.Ordinal);

        foreach (var user in users)
        {
            if (user.ExternalUserId.Length == 0)
            {
                continue;
            }

            if (!merged.TryGetValue(user.ExternalUserId, out var existing))
            {
                merged[user.ExternalUserId] = user;
                deptSets[user.ExternalUserId] = [.. user.DeptExternalIds];
                order.Add(user.ExternalUserId);
                continue;
            }

            var depts = deptSets[user.ExternalUserId];
            foreach (var dept in user.DeptExternalIds)
            {
                if (!depts.Contains(dept, StringComparer.Ordinal))
                {
                    depts.Add(dept);
                }
            }

            merged[user.ExternalUserId] = existing with
            {
                PrimaryDeptExternalId = existing.PrimaryDeptExternalId ?? user.PrimaryDeptExternalId,
                DeptExternalIds = depts
            };
        }

        return [.. order.Select(id => merged[id])];
    }
}
