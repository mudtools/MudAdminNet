using System.Security.Cryptography;
using System.Text;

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
    IReadOnlyDictionary<string, long> UserIdsByNickName,
    IReadOnlyDictionary<string, long> DeptIdsByPath,
    IReadOnlyDictionary<string, string> PathByDeptExternalId,
    IReadOnlyDictionary<string, long> ManagerLocalIds);

/// <summary>
/// 账号策略：认领（union_id &gt; employee_no &gt; nick_name+主部门 &gt; user_name+主部门）与账户查重，
/// 产出每个外部用户的本地归属、主部门与冲突告警；冲突一律跳过并告警，不自动合并同名账号。
/// 账号名缺省时按 工号 → 邮箱本地部分 → provider_外部标识 的默认模板生成，并做清洗、长度收敛与唯一后缀消解。
/// </summary>
public sealed class OrgSyncAccountPolicy(IOrgAccountQueries queries)
{
    /// <summary>账号名长度上限（与 SysUser.MaxUserNameLength 对齐，模块不引用 Domain）</summary>
    private const int MaxUserNameLength = 30;

    /// <summary>昵称长度上限</summary>
    private const int MaxNickNameLength = 30;

    /// <summary>工号长度上限</summary>
    private const int MaxEmployeeNoLength = 64;

    /// <summary>邮箱长度上限</summary>
    private const int MaxEmailLength = 50;

    /// <summary>手机号长度上限</summary>
    private const int MaxPhoneLength = 11;

    /// <summary>唯一后缀消解时保留的基础名长度上限（给 _n / _hash 留位）</summary>
    private const int SuffixBaseLength = 28;

    /// <summary>哈希后缀形态下的基础名长度上限（25 + '_' + 4 = 30）</summary>
    private const int HashBaseLength = 25;

    public async Task<IReadOnlyList<OrgUserDecision>> DecideAsync(OrgAccountContext context,
        CancellationToken ct = default)
    {
        var providedNames = new List<string>();
        var queryNames = new List<string>();
        var nickNames = new List<string>();
        var employeeNos = new List<string>();
        var rawCandidates = new string[context.Users.Count];

        for (var i = 0; i < context.Users.Count; i++)
        {
            var node = context.Users[i];
            var name = CleanUserName(node.UserName);
            if (name.Length > 0)
            {
                providedNames.Add(name);
                queryNames.Add(name);
            }

            var nick = Normalize(node.NickName);
            if (nick.Length > 0)
            {
                nickNames.Add(nick);
            }

            var employeeNo = Normalize(node.EmployeeNo);
            if (employeeNo.Length > 0)
            {
                employeeNos.Add(employeeNo);
            }

            // 生成候选一并纳入查重，避免落库阶段才发现冲突
            rawCandidates[i] = name.Length == 0 ? BuildRawCandidate(node, context.ProviderCode) : string.Empty;
            if (rawCandidates[i].Length > 0)
            {
                queryNames.Add(rawCandidates[i]);
            }
        }

        var existingUserNames = new HashSet<string>(
            await queries.ListExistingUserNamesAsync(queryNames, ct), StringComparer.Ordinal);
        var existingNickNames = new HashSet<string>(
            await queries.ListExistingNickNamesAsync(nickNames, ct), StringComparer.Ordinal);
        var existingEmployeeNos = new HashSet<string>(
            await queries.ListExistingEmployeeNosAsync(employeeNos, ct), StringComparer.Ordinal);

        // 同一批内先解析的名字对后续候选可见，防止批内重名（不含待生成的候选自身）
        var reservedNames = new HashSet<string>(providedNames, StringComparer.Ordinal);
        var decisions = new List<OrgUserDecision>(context.Users.Count);
        foreach (var (node, rawCandidate) in context.Users.Zip(rawCandidates))
        {
            decisions.Add(DecideOne(context, node, rawCandidate, existingUserNames, existingNickNames,
                existingEmployeeNos, reservedNames));
        }

        return decisions;
    }

    private static OrgUserDecision DecideOne(
        OrgAccountContext context,
        OrgUserNode node,
        string rawCandidate,
        ISet<string> existingUserNames,
        ISet<string> existingNickNames,
        ISet<string> existingEmployeeNos,
        ISet<string> reservedNames)
    {
        var warnings = new List<string>();
        var externalKey = $"user|{node.ExternalUserId}";
        var userName = CleanUserName(node.UserName);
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
        if (localUserId == 0 && userName.Length > 0)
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

        // 字段裁剪：超长不中断整批，按方案写入告警
        if (nickName.Length > MaxNickNameLength)
        {
            nickName = nickName[..MaxNickNameLength];
            warnings.Add($"昵称超长已截断到 {MaxNickNameLength} 字");
        }
        if (employeeNo.Length > MaxEmployeeNoLength)
        {
            employeeNo = employeeNo[..MaxEmployeeNoLength];
            warnings.Add($"工号超长已截断到 {MaxEmployeeNoLength} 字");
        }

        string? email = Normalize(node.Email);
        if (email.Length > MaxEmailLength)
        {
            email = string.Empty;
            warnings.Add("邮箱超长已丢弃");
        }

        var phone = NormalizePhone(node.PhoneNumber);
        if (phone is null && !string.IsNullOrWhiteSpace(node.PhoneNumber))
        {
            warnings.Add("手机号格式非法已丢弃");
        }

        if (!exists)
        {
            if (userName.Length == 0)
            {
                userName = ResolveGeneratedUserName(rawCandidate, context.ProviderCode, node.ExternalUserId,
                    existingUserNames, reservedNames);
                if (userName.Length == 0)
                {
                    return Skip(node, null, warnings, "三方未提供可用账号名，已跳过");
                }
                warnings.Add("三方未提供账号名，已按工号/邮箱/外部标识合成");
            }
            else if (IsOccupiedByOther(existingUserNames, userName, localUserId, context.UserIdsByName))
            {
                return Skip(node, localUserId, warnings, "账号名已被其他本地账号占用");
            }
        }

        if (nickName.Length == 0)
        {
            nickName = userName;
        }
        else if (IsOccupiedByOther(existingNickNames, nickName, localUserId, context.UserIdsByNickName))
        {
            return Skip(node, localUserId, warnings, "昵称与其他本地账号冲突");
        }

        if (employeeNo.Length > 0 && localUserId == 0 && existingEmployeeNos.Contains(employeeNo))
        {
            return Skip(node, null, warnings, "工号已被占用且无绑定可归并");
        }

        var managerId = ResolveManagerId(context, node, localUserId);

        var normalized = node with
        {
            UserName = userName,
            NickName = nickName,
            EmployeeNo = employeeNo.Length == 0 ? null : employeeNo,
            Email = email.Length == 0 ? null : email,
            PhoneNumber = phone
        };
        return new OrgUserDecision(
            normalized,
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
        IReadOnlyDictionary<string, long> ownerIds)
        => existing.Contains(value) &&
           (!ownerIds.TryGetValue(value, out var ownerId) || ownerId != localUserId);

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

    /// <summary>主部门解析：优先三方声明的主部门，缺失时退回部门集合首项。</summary>
    private static (string? ExternalDeptId, string? Path) ResolvePrimaryDept(OrgAccountContext context,
        OrgUserNode node)
    {
        var externalDeptId = node.PrimaryDeptExternalId;
        if (string.IsNullOrWhiteSpace(externalDeptId))
        {
            externalDeptId = node.DeptExternalIds.FirstOrDefault();
        }
        if (externalDeptId is null)
        {
            return (null, null);
        }

        return (externalDeptId, context.PathByDeptExternalId.GetValueOrDefault(externalDeptId));
    }

    private static List<long> ResolveDeptIds(OrgAccountContext context, OrgUserNode node, long primaryDeptId)
    {
        var ids = new List<long> { primaryDeptId };
        foreach (var externalDeptId in node.DeptExternalIds)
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

    /// <summary>
    /// 生成候选：工号 → 邮箱本地部分 → provider_外部标识（方案默认模板顺序，末级加源前缀避免跨源撞名）。
    /// </summary>
    private static string BuildRawCandidate(OrgUserNode node, string providerCode)
    {
        var employeeNo = CleanUserName(node.EmployeeNo);
        if (employeeNo.Length > 0)
        {
            return employeeNo;
        }

        var email = Normalize(node.Email);
        var at = email.IndexOf('@');
        if (at > 0 && CleanUserName(email[..at]).Length > 0)
        {
            return email[..at];
        }

        return SynthesizeUserName(providerCode, node.ExternalUserId);
    }

    /// <summary>
    /// 生成账号名的唯一化：先尝试原值，再追加 _2.._9，仍冲突改用 25 + '_' + 4 位哈希（整体 ≤ 30）。
    /// 命中既有或本批已占用的名字即让位。
    /// </summary>
    private static string ResolveGeneratedUserName(string rawCandidate, string providerCode, string externalUserId,
        ISet<string> existing, ISet<string> reserved)
    {
        var clean = CleanUserName(rawCandidate);
        if (clean.Length == 0)
        {
            clean = CleanUserName($"{providerCode}_{externalUserId}");
        }
        if (clean.Length == 0)
        {
            return string.Empty;
        }

        var taken = new HashSet<string>(existing, StringComparer.Ordinal);
        foreach (var name in reserved)
        {
            taken.Add(name);
        }

        if (taken.Add(clean))
        {
            reserved.Add(clean);
            return clean;
        }

        var basePath = clean.Length > SuffixBaseLength ? clean[..SuffixBaseLength] : clean;
        for (var i = 2; i <= 9; i++)
        {
            var candidate = $"{basePath}_{i}";
            if (taken.Add(candidate))
            {
                reserved.Add(candidate);
                return candidate;
            }
        }

        var hash = HashSuffix(rawCandidate.Length > 0 ? rawCandidate : clean);
        var hashBase = clean.Length > HashBaseLength ? clean[..HashBaseLength] : clean;
        var hashed = $"{hashBase}_{hash}";
        if (taken.Add(hashed))
        {
            reserved.Add(hashed);
            return hashed;
        }

        return string.Empty;
    }

    /// <summary>清洗账号名：非法字符替换为下划线、去首尾下划线、长度收敛到 30。</summary>
    public static string CleanUserName(string? value)
    {
        var chars = new List<char>();
        foreach (var c in (value ?? string.Empty).Trim().ToLowerInvariant())
        {
            chars.Add(c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' ? c : '_');
        }

        var name = new string(chars.ToArray()).Trim('_');
        if (name.Length > MaxUserNameLength)
        {
            name = name[..MaxUserNameLength].Trim('_');
        }
        return name;
    }

    /// <summary>
    /// 合成账号名（provider_外部标识前 8 位，非法字符剔除），用于无工号/邮箱时的兜底。
    /// 同输入必须同输出（禁止随机后缀），否则二次同步会生成不同账号名。
    /// </summary>
    public static string SynthesizeUserName(string providerCode, string externalUserId)
    {
        var prefix = CleanUserName(providerCode);
        if (prefix.Length == 0)
        {
            prefix = "user";
        }

        var tail = new string((externalUserId ?? string.Empty).ToLowerInvariant()
            .Where(static c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_')
            .ToArray());
        if (tail.Length > 8)
        {
            tail = tail[..8];
        }

        if (tail.Length == 0)
        {
            tail = HashSuffix(externalUserId ?? string.Empty);
        }

        var candidate = $"{prefix}_{tail}";
        return candidate.Length > MaxUserNameLength ? candidate[..MaxUserNameLength].Trim('_') : candidate;
    }

    /// <summary>稳定哈希后缀（SHA256 前 4 位十六进制），同输入同输出，供账号唯一化与诊断。</summary>
    public static string HashSuffix(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes)[..4].ToLowerInvariant();
    }

    private static string? NormalizePhone(string? phoneNumber)
    {
        var value = Normalize(phoneNumber);
        if (value.Length == 0)
        {
            return null;
        }

        if (value.StartsWith("+86", StringComparison.Ordinal))
        {
            value = value[3..];
        }
        else if (value.StartsWith("86", StringComparison.Ordinal) && value.Length > MaxPhoneLength)
        {
            value = value[2..];
        }

        return value.Length <= MaxPhoneLength && value.All(char.IsDigit) ? value : null;
    }

    private static string Normalize(string? value)
        => value?.Trim() ?? string.Empty;
}
