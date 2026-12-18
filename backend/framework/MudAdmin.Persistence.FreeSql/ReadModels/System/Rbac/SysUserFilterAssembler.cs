using FreeSql;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Domain.System;
using MudAdmin.Infrastructure.Abstractions.Persistence.DataPermission;
using MudAdmin.Persistence.FreeSql.Directories;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 用户筛选组装器：列表 / 导出 / 下拉 / 按部门 / 已分配 / 未分配共用同一条筛选 + 数据权限链。
/// 与应用层查询记录 <c>SysUserFilter</c>（筛选条件载体）同名不同物，故带 Assembler 后缀。
/// 任何筛选口径调整只改这里，杜绝"同一用户在列表与导出结果不一致"。
/// </summary>
internal static class SysUserFilterAssembler
{
    /// <summary>按条件裁剪查询并叠加 system:user:list 数据权限；返回可直接分页/计数的 ISelect。</summary>
    public static async Task<ISelect<SysUser>> ApplyAsync(ReadScope scope, UserPageCriteria criteria,
        CancellationToken cancellationToken)
    {
        var select = scope.Fsql.Select<SysUser>()
            .WhereIf(criteria.UserId.HasValue, a => a.UserId == criteria.UserId!.Value)
            .WhereIf(!string.IsNullOrEmpty(criteria.UserName), a => a.UserName.Contains(criteria.UserName!))
            .WhereIf(!string.IsNullOrEmpty(criteria.NickName), a => a.NickName.Contains(criteria.NickName!))
            .WhereIf(!string.IsNullOrEmpty(criteria.Status), a => a.Status == criteria.Status)
            .WhereIf(!string.IsNullOrEmpty(criteria.PhoneNumber), a => a.PhoneNumber!.Contains(criteria.PhoneNumber!))
            .WhereIf(!string.IsNullOrWhiteSpace(criteria.Keyword), a =>
                a.UserName.Contains(criteria.Keyword!) ||
                a.NickName.Contains(criteria.Keyword!) ||
                a.Email!.Contains(criteria.Keyword!) ||
                a.PhoneNumber!.Contains(criteria.Keyword!))
            .WhereIf(criteria.BeginTime.HasValue, a => a.CreateTime >= criteria.BeginTime)
            .WhereIf(criteria.EndTime.HasValue, a => a.CreateTime < criteria.EndTime);

        if (criteria.UserIds is { Count: > 0 } userIds)
        {
            select = select.Where(a => userIds.Contains(a.UserId));
        }

        if (criteria.ExcludeUserIds is { Count: > 0 } excludeIds)
        {
            select = select.Where(a => !excludeIds.Contains(a.UserId));
        }

        switch (criteria.Mode)
        {
            case UserRestrictMode.Include:
                var includeIds = criteria.RestrictedUserIds ?? [];
                if (includeIds.Count > 0)
                {
                    select = select.Where(a => includeIds.Contains(a.UserId));
                }
                break;
            case UserRestrictMode.Exclude:
                var restrictedIds = criteria.RestrictedUserIds ?? [];
                if (restrictedIds.Count > 0)
                {
                    select = select.Where(a => !restrictedIds.Contains(a.UserId));
                }
                break;
        }

        if (criteria.ExactDeptId is { } exactDeptId)
        {
            // 下拉/按部门查询沿用源端口径：只取该部门直属用户，不展开子树
            select = select.Where(a => a.DeptId == exactDeptId);
        }

        if (criteria.DeptId.HasValue)
        {
            var deptIds = await DeptTreeHelper.GetSelfAndChildIdsAsync(scope.Fsql, criteria.DeptId.Value, cancellationToken);
            select = select.Where(a => deptIds.Contains(a.DeptId!.Value));
        }

        return await select.ApplyDataPermissionAsync(scope.CurrentUser, scope.DataScope,
            a => a.DeptId, a => a.CreateBy, "system:user:list", cancellationToken);
    }
}
