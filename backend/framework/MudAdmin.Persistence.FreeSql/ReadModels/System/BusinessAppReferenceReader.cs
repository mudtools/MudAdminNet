using FreeSql;

using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>业务应用引用校验：负责人与可见范围目标的存在性/可用性。</summary>
public sealed class BusinessAppReferenceReader(IFreeSql fsql) : ISysBusinessAppReferenceReader
{
    public async Task<IReadOnlyList<string>> ValidateAsync(long ownerUserId,
        IReadOnlyCollection<SysBusinessAppScope> scopes, CancellationToken ct = default)
    {
        var issues = new List<string>();

        var ownerExists = await fsql.Select<SysUser>()
            .Where(a => a.UserId == ownerUserId && (a.DelFlag == null || a.DelFlag == "0"))
            .AnyAsync(ct);
        if (!ownerExists)
        {
            issues.Add("应用负责人不存在或已删除");
        }

        var roleIds = ScopeIds(scopes, SysBusinessAppScopeTypes.Role);
        if (roleIds.Length > 0)
        {
            var valid = await fsql.Select<SysRole>()
                .Where(a => roleIds.Contains(a.RoleId)
                            && (a.DelFlag == null || a.DelFlag == "0")
                            && a.Status == SystemConstants.Normal)
                .ToListAsync(a => a.RoleId, ct);
            AddMissing(issues, "可见范围角色不存在或已停用", roleIds, valid);
        }

        var deptIds = ScopeIds(scopes, SysBusinessAppScopeTypes.Dept);
        if (deptIds.Length > 0)
        {
            var valid = await fsql.Select<SysDept>()
                .Where(a => deptIds.Contains(a.DeptId) && (a.DelFlag == null || a.DelFlag == "0"))
                .ToListAsync(a => a.DeptId, ct);
            AddMissing(issues, "可见范围部门不存在", deptIds, valid);
        }

        var userIds = ScopeIds(scopes, SysBusinessAppScopeTypes.User);
        if (userIds.Length > 0)
        {
            var valid = await fsql.Select<SysUser>()
                .Where(a => userIds.Contains(a.UserId)
                            && (a.DelFlag == null || a.DelFlag == "0")
                            && a.Status == SystemConstants.Normal)
                .ToListAsync(a => a.UserId, ct);
            AddMissing(issues, "可见范围用户不存在或已停用", userIds, valid);
        }

        return issues;
    }

    private static long[] ScopeIds(IReadOnlyCollection<SysBusinessAppScope> scopes, string scopeType)
        => scopes.Where(scope => scope.ScopeType == scopeType)
            .Select(scope => scope.ScopeId)
            .Distinct()
            .ToArray();

    private static void AddMissing(List<string> issues, string message, long[] expected,
        IReadOnlyCollection<long> existing)
    {
        var existingSet = existing as HashSet<long> ?? existing.ToHashSet();
        var missing = expected.Where(id => !existingSet.Contains(id)).ToArray();
        if (missing.Length > 0)
        {
            issues.Add($"{message}：{string.Join(',', missing)}");
        }
    }
}
