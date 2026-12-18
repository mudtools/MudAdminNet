using FreeSql;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>角色读侧共享投影（分页/详情/下拉共用字段映射）</summary>
internal static class SysRoleQueries
{
    public static SysRoleVo Map(SysRole a) => new()
    {
        RoleId = a.RoleId,
        RoleName = a.RoleName,
        RoleKey = a.RoleKey,
        RoleSort = a.RoleSort,
        DataScope = a.DataScope,
        MenuCheckStrictly = a.MenuCheckStrictly,
        DeptCheckStrictly = a.DeptCheckStrictly,
        Status = a.Status,
        Remark = a.Remark,
        CreateTime = a.CreateTime
    };
}
