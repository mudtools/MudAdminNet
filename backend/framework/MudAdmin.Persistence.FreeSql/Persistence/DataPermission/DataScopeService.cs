using System.Globalization;

using Microsoft.Extensions.Caching.Hybrid;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.Persistence.FreeSql.Persistence.DataPermission;

/// <summary>
/// 数据权限服务实现（对应源 @sdss）：
/// getRoleCustom → sys_role_dept（单表索引查询，不缓存）；
/// getDeptAndChild → sys_dept 祖级链（ancestors 含本部门），HybridCache 缓存，
/// 键含全局版本号 datascope:dept:ver：部门写命令递增版本即整体失效，无需逐祖先链精确逐出。
/// </summary>
public class DataScopeService(IFreeSql fsql, HybridCache hybrid, ICacheStore cache) : IDataScopeService
{
    private static readonly HybridCacheEntryOptions CacheOptions = new()
    {
        Expiration = TimeSpan.FromMinutes(10)
    };

    public async Task<IReadOnlyList<long>> GetRoleCustomAsync(long roleId, CancellationToken ct = default)
        => await fsql.Select<SysRoleDept>()
            .Where(a => a.RoleId == roleId)
            .ToListAsync(a => a.DeptId, ct);

    public async Task<IReadOnlyList<long>> GetDeptAndChildAsync(long deptId, CancellationToken ct = default)
    {
        var version = await cache.GetAsync<long>(CacheConstants.DeptScopeVersionKey, ct);
        var cacheKey = $"datascope:dept:{version}:{deptId}";
        return await hybrid.GetOrCreateAsync<IReadOnlyList<long>>(cacheKey, async token =>
        {
            // 全量部门（逻辑删除已由全局过滤器过滤），内存构建子树：祖先链包含 deptId 或自身
            var all = await fsql.Select<SysDept>().ToListAsync(token);
            var result = new List<long> { deptId };
            foreach (var dept in all)
            {
                if (dept.DeptId == deptId)
                {
                    continue;
                }
                var ancestors = dept.Ancestors?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? [];
                if (ancestors.Contains(deptId.ToString(CultureInfo.CurrentCulture)))
                {
                    result.Add(dept.DeptId);
                }
            }
            return result;
        }, CacheOptions, cancellationToken: ct);
    }
}