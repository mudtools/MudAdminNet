using FreeSql;

using RuoYi.Api.Contracts.Security;
using RuoYi.Domain.Shared;
using RuoYi.Domain.System;

namespace RuoYi.Infrastructure.Persistence.DataPermission;

/// <summary>
/// 数据权限服务实现（对应源 @sdss）：
/// getRoleCustom → sys_role_dept；getDeptAndChild → sys_dept 祖级链（ancestors 含本部门）。
/// </summary>
public class DataScopeService : IDataScopeService
{
    private readonly IFreeSql _fsql;

    public DataScopeService(IFreeSql fsql)
    {
        _fsql = fsql;
    }

    public async Task<IReadOnlyList<long>> GetRoleCustomAsync(long roleId, CancellationToken ct = default)
        => await _fsql.Select<SysRoleDept>()
            .Where(a => a.RoleId == roleId)
            .ToListAsync(a => a.DeptId, ct);

    public async Task<IReadOnlyList<long>> GetDeptAndChildAsync(long deptId, CancellationToken ct = default)
    {
        // 全量部门（逻辑删除已由全局过滤器过滤），内存构建子树：祖先链包含 deptId 或自身
        var all = await _fsql.Select<SysDept>().ToListAsync(ct);
        var result = new List<long> { deptId };
        foreach (var dept in all)
        {
            if (dept.DeptId == deptId)
            {
                continue;
            }
            var ancestors = dept.Ancestors?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? [];
            if (ancestors.Contains(deptId.ToString()))
            {
                result.Add(dept.DeptId);
            }
        }
        return result;
    }
}