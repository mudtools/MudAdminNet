using System.Linq.Expressions;

using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.ReadModels.System;

/// <summary>
/// 用户读侧唯一投影：sys_user → SysUserVo（含 CAS 版本）。
/// 分页 / 导出 / 下拉 / 按部门 / 角色用户列表 / 详情回显共用同一字段口径，新增字段只改这里。
/// </summary>
internal static class SysUserProjection
{
    public static Expression<Func<SysUser, SysUserVo>> ToVo { get; } = a => new SysUserVo
    {
        UserId = a.UserId,
        DeptId = a.DeptId,
        ManagerId = a.ManagerId,
        UserName = a.UserName,
        NickName = a.NickName,
        UserType = a.UserType,
        Email = a.Email,
        PhoneNumber = a.PhoneNumber,
        Gender = a.Gender,
        Avatar = a.Avatar,
        Status = a.Status,
        LoginIp = a.LoginIp,
        LoginDate = a.LoginDate,
        Remark = a.Remark,
        CreateTime = a.CreateTime,
        UpdateTime = a.UpdateTime,
        // 编辑表单回传做强 CAS 的期望版本
        Version = a.Version
    };
}
