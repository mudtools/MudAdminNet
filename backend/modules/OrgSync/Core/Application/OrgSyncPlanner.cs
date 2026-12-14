using MudAdmin.Modules.OrgSync.Application.Ports;
using MudAdmin.Modules.OrgSync.Dtos;

namespace MudAdmin.Modules.OrgSync.Application;

/// <summary>部门新建/更新（父部门取外部父键，执行侧解析为本地 id）。</summary>
public sealed record DeptUpsertOp(long? LocalDeptId, string ExternalDeptId, string? ParentExternalDeptId,
    OrgDeptNode Node) : OrgSyncPlanOp;

/// <summary>部门停用（三方删除且本地无子部门/无用户；不物理删除）。</summary>
public sealed record DeptDisableOp(long LocalDeptId, string Name) : OrgSyncPlanOp;

/// <summary>用户批次写入（每批一个事务，批内任一失败整批回滚）。</summary>
public sealed record UserBatchOp(int Index, IReadOnlyList<OrgUserDecision> Items) : OrgSyncPlanOp;

/// <summary>用户停用（三方删除/离职）。</summary>
public sealed record UserDisableOp(long LocalUserId, string UserName) : OrgSyncPlanOp;

/// <summary>计划操作基类。</summary>
public abstract record OrgSyncPlanOp;

/// <summary>计划请求（Executor 预取上下文后注入纯函数 Planner）。</summary>
public sealed record OrgSyncPlanRequest(
    string Source,
    bool DryRun,
    int ChunkSize,
    IReadOnlyList<OrgDeptNode> Depts,
    IReadOnlyList<OrgUserDecision> UserDecisions,
    IReadOnlyDictionary<string, long> DeptBindingLocalIds,
    IReadOnlyList<string> BoundExternalDeptIds,
    IReadOnlyDictionary<long, int> LocalDeptChildCounts,
    IReadOnlyDictionary<long, int> LocalDeptUserCounts);

/// <summary>同步计划（只读操作序列 + 统计 + 告警）。</summary>
public sealed record OrgSyncPlan(
    string Source,
    bool DryRun,
    int ChunkSize,
    IReadOnlyList<OrgSyncPlanOp> Ops,
    IReadOnlyDictionary<string, int> Counts,
    IReadOnlyList<string> Warnings);

/// <summary>
/// 计划器（纯函数）：部门按层级排序的新建/更新/停用 + 用户认领后的分批写入/停用。
/// 删除部门一律降级为停用，避免误删本地数据。
/// </summary>
public static class OrgSyncPlanner
{
    /// <summary>统计键：dept_create / dept_update / dept_disable / user_create / user_update / user_disable / skip</summary>
    public static readonly string[] CountKeys =
        ["dept_create", "dept_update", "dept_disable", "user_create", "user_update", "user_disable", "skip"];

    public static OrgSyncPlan Plan(OrgSyncPlanRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ops = new List<OrgSyncPlanOp>();
        var warnings = new List<string>();
        var counts = CountKeys.ToDictionary(key => key, _ => 0);
        var chunkSize = Math.Clamp(request.ChunkSize, 1, 200);

        AppendDeptOps(request, ops, warnings, counts);
        AppendUserOps(request, ops, warnings, counts, chunkSize);

        return new OrgSyncPlan(request.Source, request.DryRun, chunkSize,
            [.. ops], counts, [.. warnings]);
    }

    private static void AppendDeptOps(OrgSyncPlanRequest request, List<OrgSyncPlanOp> ops,
        List<string> warnings, Dictionary<string, int> counts)
    {
        var ordered = request.Depts
            .OrderBy(d => DepthOf(request.Depts, d))
            .ThenBy(d => d.OrderNum)
            .ThenBy(d => d.ExternalDeptId, StringComparer.Ordinal)
            .ToList();

        foreach (var node in ordered)
        {
            if (string.IsNullOrWhiteSpace(node.ExternalDeptId))
            {
                warnings.Add($"部门 {node.Name} 缺少外部 id，已跳过");
                counts["skip"]++;
                continue;
            }

            var localId = request.DeptBindingLocalIds.GetValueOrDefault($"dept|{node.ExternalDeptId}");
            if (node.Enabled)
            {
                ops.Add(new DeptUpsertOp(localId == 0 ? null : localId, node.ExternalDeptId,
                    node.ParentExternalDeptId, node));
                counts[localId == 0 ? "dept_create" : "dept_update"]++;
            }
            else if (localId != 0)
            {
                ops.Add(new DeptDisableOp(localId, node.Name));
                counts["dept_disable"]++;
            }
        }

        AppendRemovedDeptOps(request, ops, warnings, counts);
    }

    private static void AppendRemovedDeptOps(OrgSyncPlanRequest request, List<OrgSyncPlanOp> ops,
        List<string> warnings, Dictionary<string, int> counts)
    {
        var present = request.Depts.Select(d => d.ExternalDeptId).ToHashSet(StringComparer.Ordinal);
        foreach (var boundExternalId in request.BoundExternalDeptIds
                     .Where(id => !present.Contains(id)).OrderBy(id => id, StringComparer.Ordinal))
        {
            var localId = request.DeptBindingLocalIds.GetValueOrDefault($"dept|{boundExternalId}");
            if (localId == 0)
            {
                continue;
            }

            var childCount = request.LocalDeptChildCounts.GetValueOrDefault(localId);
            var userCount = request.LocalDeptUserCounts.GetValueOrDefault(localId);
            if (childCount != 0 || userCount != 0)
            {
                warnings.Add($"三方部门 {boundExternalId} 已不存在，但本地仍有 {childCount} 个子部门/{userCount} 个用户，未停用");
                counts["skip"]++;
                continue;
            }

            ops.Add(new DeptDisableOp(localId, boundExternalId));
            counts["dept_disable"]++;
        }
    }

    private static void AppendUserOps(OrgSyncPlanRequest request, List<OrgSyncPlanOp> ops,
        List<string> warnings, Dictionary<string, int> counts, int chunkSize)
    {
        var writable = new List<OrgUserDecision>();
        foreach (var decision in request.UserDecisions.OrderBy(d => d.Node.UserName, StringComparer.Ordinal))
        {
            if (decision.Skip)
            {
                warnings.Add($"用户 {decision.Node.UserName} 已跳过：{string.Join("；", decision.Warnings)}");
                counts["skip"]++;
                continue;
            }

            if (decision.Disable && decision.LocalUserId.HasValue)
            {
                ops.Add(new UserDisableOp(decision.LocalUserId.Value, decision.Node.UserName));
                counts["user_disable"]++;
                continue;
            }

            if (!decision.Disable && decision.LocalUserId is null && !decision.Exists)
            {
                counts["user_create"]++;
            }
            else
            {
                counts["user_update"]++;
            }
            writable.Add(decision);
        }

        var index = 0;
        foreach (var chunk in writable.Chunk(Math.Max(chunkSize, 1)))
        {
            ops.Add(new UserBatchOp(index++, [.. chunk]));
        }
    }

    /// <summary>节点深度（根为 0）：用于先建父后建子，避免 parent_id 悬空</summary>
    public static int DepthOf(IReadOnlyList<OrgDeptNode> depts, OrgDeptNode node)
    {
        var depth = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var current = node;
        while (!string.IsNullOrWhiteSpace(current.ParentExternalDeptId) && depth <= depts.Count)
        {
            if (!seen.Add(current.ExternalDeptId))
            {
                break;
            }
            var parent = depts.FirstOrDefault(d =>
                string.Equals(d.ExternalDeptId, current.ParentExternalDeptId, StringComparison.Ordinal));
            if (parent is null)
            {
                break;
            }
            depth++;
            current = parent;
        }
        return depth;
    }
}
