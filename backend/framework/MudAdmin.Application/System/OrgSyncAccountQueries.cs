using MudAdmin.Api.Contracts.OrgSync;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Application.System;

/// <summary>
/// 同步账户查询端口实现：账号策略与执行器共用的唯一性/认领键解析，
/// 全部走本地用户与部门读侧，模块不接触 Domain / Persistence。
/// </summary>
public sealed class OrgSyncAccountQueries(ISysUserRepository userRepository,
    ISysDeptRepository deptRepository) : IOrgAccountQueries
{
    public async Task<bool> ExistsUserNameAsync(string userName, long? excludeUserId,
        CancellationToken ct = default)
    {
        var user = await userRepository.GetByUserNameAsync(userName, ct);
        return user is not null && user.UserId != excludeUserId;
    }

    public async Task<bool> ExistsNickNameAsync(string nickName, long? excludeUserId,
        CancellationToken ct = default)
    {
        var rows = await userRepository.ListByNickNamesAsync([nickName], ct);
        return rows.Any(r => r.UserId != excludeUserId);
    }

    public async Task<bool> ExistsEmployeeNoAsync(string employeeNo, long? excludeUserId,
        CancellationToken ct = default)
    {
        var rows = await userRepository.ListByEmployeeNosAsync([employeeNo], ct);
        return rows.Any(r => r.UserId != excludeUserId);
    }

    public async Task<IReadOnlyDictionary<string, long>> ResolveDeptIdsByNamesAsync(
        IEnumerable<string> deptPaths, CancellationToken ct = default)
    {
        var paths = deptPaths.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToArray();
        var result = new Dictionary<string, long>();
        if (paths.Length == 0)
        {
            return result;
        }

        var rows = await deptRepository.ListPathRowsAsync(ct);
        var pathById = BuildPaths(rows);
        foreach (var (deptId, path) in pathById)
        {
            if (paths.Contains(path, StringComparer.Ordinal))
            {
                result[path] = deptId;
            }
        }

        return result;
    }

    public async Task<IReadOnlyDictionary<long, string>> ListDeptPathsAsync(IEnumerable<long> deptIds,
        CancellationToken ct = default)
    {
        var ids = deptIds.Where(id => id != 0).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return new Dictionary<long, string>();
        }

        var rows = await deptRepository.ListPathRowsAsync(ct);
        var pathById = BuildPaths(rows);
        return pathById.Where(p => ids.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value);
    }

    public async Task<IReadOnlyDictionary<string, long>> ResolveUserIdsByNamesAsync(IEnumerable<string> userNames,
        CancellationToken ct = default)
    {
        var names = userNames.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToArray();
        if (names.Length == 0)
        {
            return new Dictionary<string, long>();
        }

        var rows = await userRepository.ListByUserNamesAsync(names, ct);
        return rows.GroupBy(r => r.UserName).ToDictionary(g => g.Key, g => g.First().UserId);
    }

    public async Task<IReadOnlyDictionary<string, long>> ResolveUserIdsByNickNamesAsync(
        IEnumerable<string> nickNames, CancellationToken ct = default)
    {
        var names = nickNames.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToArray();
        if (names.Length == 0)
        {
            return new Dictionary<string, long>();
        }

        var rows = await userRepository.ListByNickNamesAsync(names, ct);
        return rows.GroupBy(r => r.NickName).ToDictionary(g => g.Key, g => g.First().UserId);
    }

    public async Task<IReadOnlyCollection<string>> ListExistingUserNamesAsync(IEnumerable<string> userNames,
        CancellationToken ct = default)
    {
        var names = userNames.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToArray();
        if (names.Length == 0)
        {
            return [];
        }

        var rows = await userRepository.ListByUserNamesAsync(names, ct);
        return [.. rows.Select(r => r.UserName).Distinct()];
    }

    public async Task<IReadOnlyCollection<string>> ListExistingNickNamesAsync(IEnumerable<string> nickNames,
        CancellationToken ct = default)
    {
        var names = nickNames.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToArray();
        if (names.Length == 0)
        {
            return [];
        }

        var rows = await userRepository.ListByNickNamesAsync(names, ct);
        return [.. rows.Select(r => r.NickName).Distinct()];
    }

    public async Task<IReadOnlyCollection<string>> ListExistingEmployeeNosAsync(IEnumerable<string> employeeNos,
        CancellationToken ct = default)
    {
        var nos = employeeNos.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToArray();
        if (nos.Length == 0)
        {
            return [];
        }

        var rows = await userRepository.ListByEmployeeNosAsync(nos, ct);
        return [.. rows.Select(r => r.EmployeeNo).Where(v => v is not null).Select(v => v!).Distinct()];
    }

    public async Task<IReadOnlyDictionary<string, long>> ResolveUserIdsByEmployeeNosAsync(
        IEnumerable<string> employeeNos, CancellationToken ct = default)
    {
        var nos = employeeNos.Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToArray();
        if (nos.Length == 0)
        {
            return new Dictionary<string, long>();
        }

        var rows = await userRepository.ListByEmployeeNosAsync(nos, ct);
        return rows.Where(r => r.EmployeeNo is not null)
            .GroupBy(r => r.EmployeeNo!)
            .ToDictionary(g => g.Key, g => g.First().UserId);
    }

    public async Task<IReadOnlyDictionary<long, OrgDeptLoad>> GetDeptLoadAsync(IEnumerable<long> deptIds,
        CancellationToken ct = default)
    {
        var ids = deptIds.Where(id => id != 0).Distinct().ToArray();
        var result = new Dictionary<long, OrgDeptLoad>();
        if (ids.Length == 0)
        {
            return result;
        }

        var rows = await deptRepository.ListPathRowsAsync(ct);
        foreach (var deptId in ids)
        {
            var childCount = rows.Count(r =>
                r.DeptId != deptId && SysDept.ParseAncestors(r.Ancestors).Contains(deptId));
            var userCount = (await userRepository.GetUserIdsByDeptIdAsync(deptId, false, ct)).Count;
            result[deptId] = new OrgDeptLoad(childCount, userCount);
        }

        return result;
    }

    private static IReadOnlyDictionary<long, string> BuildPaths(IReadOnlyList<SysDeptPathRow> rows)
    {
        var byId = rows.ToDictionary(r => r.DeptId);
        var paths = new Dictionary<long, string>();
        foreach (var row in rows)
        {
            var parts = new List<string>();
            var current = row;
            var guard = 0;
            while (guard++ <= 64)
            {
                parts.Add(current.DeptName);
                var ancestors = SysDept.ParseAncestors(current.Ancestors);
                var parent = ancestors.LastOrDefault();
                if (parent == 0 || !byId.TryGetValue(parent, out current))
                {
                    break;
                }
            }

            parts.Reverse();
            paths[row.DeptId] = string.Join('/', parts);
        }

        return paths;
    }
}
