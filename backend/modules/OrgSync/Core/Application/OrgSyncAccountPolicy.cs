using MudAdmin.Api.Contracts.OrgSync;
using MudAdmin.Modules.OrgSync.Application.Ports;
using MudAdmin.Modules.OrgSync.Dtos;

namespace MudAdmin.Modules.OrgSync.Application;

/// <summary>
/// 账号决策上下文：调用方（Executor）预取快照与本地映射后注入，保证 Planner/AccountPolicy 可纯函数化测试。
/// </summary>
public sealed record OrgAccountContext(
    string Source,
    string ProviderCode,
    IReadOnlyList<OrgUserNode> Users,
    IReadOnlyDictionary<string, long> BindingLocalIdsByExternalId,
    IReadOnlyDictionary<string, long> BindingLocalIdsByUnionId,
    IReadOnlyDictionary<string, long> BindingLocalIdsByEmployeeNo,
    IReadOnlyDictionary<string, long> BindingLocalIdsByNickKey,
    IReadOnlyDictionary<string, long> BindingLocalIdsByNameKey,
    IReadOnlyDictionary<string, long> UserIdsByName,
    IReadOnlyDictionary<string, long> DeptIdsByPath,
    IReadOnlyDictionary<string, string> PathByDeptExternalId,
    IReadOnlyDictionary<string, long> ManagerLocalIds);

/// <summary>
/// 账号策略：认领（union_id &gt; employee_no &gt; nick_name+主部门 &gt; user_name+主部门）与账户查重，
/// 产出每个外部用户的本地归属、主部门与冲突告警；冲突一律跳过并告警，不自动合并同名账号。
/// </summary>
public sealed class OrgSyncAccountPolicy(IOrgAccountQueries queries)
{
    /// <summary>外部标识合成账号时保留的字符集</summary>
    private const string SyntheticUserNameChars = "abcdefghijklmnopqrstuvwxyz0123456789_";

    public async Task<IReadOnlyList<OrgUserDecision>> DecideAsync(OrgAccountContext context,
        CancellationToken ct = default)
    {
        var userNames = context.Users.Select(u => Normalize(u.UserName)).Where(v => v.Length > 0).Distinct()
            .ToArray();
        var nickNames = context.Users.Select(u => Normalize(u.NickName)).Where(v => v.Length > 0).Distinct()
            .ToArray();
        var employeeNos = context.Users.Select(u => Normalize(u.EmployeeNo)).Where(v => v.Length > 0).Distinct()
            .ToArray();

        var existingUserNames = new HashSet<string>(
            await queries.ListExistingUserNamesAsync(userNames, ct));
        var existingNickNames = new HashSet<string>(
            await queries.ListExistingNickNamesAsync(nickNames, ct));
        var existingEmployeeNos = new HashSet<string>(
            await queries.ListExistingEmployeeNosAsync(employeeNos, ct));

        var decisions = new List<OrgUserDecision>(context.Users.Count);
        foreach (var node in context.Users.OrderBy(u => u.UserName, StringComparer.Ordinal))
        {
            decisions.Add(DecideOne(context, node, existingUserNames, existingNickNames, existingEmployeeNos,
                context.UserIdsByName));
        }

        return decisions;
    }

    private static OrgUserDecision DecideOne(
        OrgAccountContext context,
        OrgUserNode node,
        ISet<string> existingUserNames,
        ISet<string> existingNickNames,
        ISet<string> existingEmployeeNos,
        IReadOnlyDictionary<string, long> ownerIdsByName)
    {
        var warnings = new List<string>();
        var externalKey = $"user|{node.ExternalUserId}";
        var userName = Normalize(node.UserName);
        var nickName = Normalize(node.NickName);
        var employeeNo = Normalize(node.EmployeeNo);

        var localUserId = context.BindingLocalIdsByExternalId.GetValueOrDefault(externalKey);
        if (localUserId == 0 && !string.IsNullOrWhiteSpace(node.UnionId) &&
            context.BindingLocalIdsByUnionId.TryGetValue(node.UnionId, out var byUnion))
        {
            localUserId = byUnion;
            warnings.Add($"经 union_id 归并到本地用户 {byUnion}");
        }
        if (localUserId == 0 && employeeNo.Length > 0 &&
            context.BindingLocalIdsByEmployeeNo.TryGetValue(employeeNo, out var byEmployeeNo))
        {
            localUserId = byEmployeeNo;
            warnings.Add($"经工号归并到本地用户 {byEmployeeNo}");
        }

        var (primaryDeptExternalId, primaryPath) = ResolvePrimaryDept(context, node);
        if (primaryDeptExternalId is null || primaryPath is null ||
            !context.DeptIdsByPath.TryGetValue(primaryPath, out var primaryDeptId))
        {
            return new OrgUserDecision(node, localUserId == 0 ? null : localUserId, 0, [], null,
                localUserId != 0, Skip: true, Disable: false,
                [.. warnings, "主部门未匹配到本地部门，已跳过"]);
        }

        if (localUserId == 0 && nickName.Length > 0)
        {
            var nickKey = $"user|{nickName}|{primaryPath}";
            if (context.BindingLocalIdsByNickKey.TryGetValue(nickKey, out var byNick))
            {
                localUserId = byNick;
                warnings.Add($"经昵称+主部门归并到本地用户 {byNick}");
            }
        }
        if (localUserId == 0)
        {
            var nameKey = $"user|{userName}|{primaryPath}";
            if (context.BindingLocalIdsByNameKey.TryGetValue(nameKey, out var byName))
            {
                localUserId = byName;
                warnings.Add($"经账号+主部门归并到本地用户 {byName}");
            }
        }

        var exists = localUserId != 0;
        var deptIds = ResolveDeptIds(context, node, primaryDeptId);

        if (!exists)
        {
            if (userName.Length == 0)
            {
                userName = SynthesizeUserName(context.ProviderCode, node.ExternalUserId);
                warnings.Add("三方未提供账号名，已按外部标识合成");
            }
            else if (IsOccupiedByOther(existingUserNames, userName, localUserId, ownerIdsByName))
            {
                return Skip(node, localUserId, warnings, "账号名已被其他本地账号占用");
            }
        }

        if (nickName.Length == 0)
        {
            nickName = userName;
        }
        else if (IsOccupiedByOther(existingNickNames, nickName, localUserId, ownerIdsByName))
        {
            return Skip(node, localUserId, warnings, "昵称与其他本地账号冲突");
        }

        if (employeeNo.Length > 0 && localUserId == 0 && existingEmployeeNos.Contains(employeeNo))
        {
            return Skip(node, null, warnings, "工号已被占用且无绑定可归并");
        }

        var managerId = ResolveManagerId(context, node, localUserId);

        return new OrgUserDecision(
            node with { UserName = userName, NickName = nickName },
            localUserId == 0 ? null : localUserId,
            primaryDeptId,
            deptIds,
            managerId,
            exists,
            Skip: false,
            Disable: node.RemovedInSource,
            warnings);
    }

    private static bool IsOccupiedByOther(ISet<string> existing, string value, long localUserId,
        IReadOnlyDictionary<string, long> ownerIdsByName)
        => existing.Contains(value) &&
           (!ownerIdsByName.TryGetValue(value, out var ownerId) || ownerId != localUserId);

    private static long? ResolveManagerId(OrgAccountContext context, OrgUserNode node, long localUserId)
    {
        if (string.IsNullOrWhiteSpace(node.ManagerExternalUserId) ||
            string.Equals(node.ManagerExternalUserId, node.ExternalUserId, StringComparison.Ordinal) ||
            !context.ManagerLocalIds.TryGetValue(node.ManagerExternalUserId, out var managerId) ||
            managerId == localUserId)
        {
            return null;
        }
        return managerId;
    }

    private static (string? ExternalDeptId, string? Path) ResolvePrimaryDept(OrgAccountContext context,
        OrgUserNode node)
    {
        var externalDeptId = node.DeptExternalIds.FirstOrDefault();
        if (externalDeptId is null)
        {
            return (null, null);
        }

        return (externalDeptId, context.PathByDeptExternalId.GetValueOrDefault(externalDeptId));
    }

    private static List<long> ResolveDeptIds(OrgAccountContext context, OrgUserNode node, long primaryDeptId)
    {
        var ids = new List<long> { primaryDeptId };
        foreach (var externalDeptId in node.DeptExternalIds.Skip(1))
        {
            if (context.PathByDeptExternalId.TryGetValue(externalDeptId, out var path) &&
                context.DeptIdsByPath.TryGetValue(path, out var deptId) &&
                !ids.Contains(deptId))
            {
                ids.Add(deptId);
            }
        }
        return ids;
    }

    private static OrgUserDecision Skip(OrgUserNode node, long? localUserId, List<string> warnings, string reason)
    {
        warnings.Add(reason);
        return new OrgUserDecision(node, localUserId, 0, [], null, localUserId.HasValue, Skip: true, Disable: false,
            warnings);
    }

    /// <summary>合成账号名（provider_外部标识前 8 位，非法字符替换为下划线）</summary>
    public static string SynthesizeUserName(string providerCode, string externalUserId)
    {
        var prefix = string.Concat((providerCode + "_").Select(c =>
            SyntheticUserNameChars.Contains(char.ToLowerInvariant(c)) ? char.ToLowerInvariant(c) : '_'));
        var tail = string.Concat(externalUserId.Where(c => SyntheticUserNameChars.Contains(char.ToLowerInvariant(c)))
            .Select(char.ToLowerInvariant));
        if (tail.Length > 8)
        {
            tail = tail[..8];
        }
        var candidate = prefix + (tail.Length == 0 ? Guid.NewGuid().ToString("N")[..8] : tail);
        return candidate.Length > 20 ? candidate[..20] : candidate;
    }

    private static string Normalize(string? value)
        => value?.Trim() ?? string.Empty;
}
