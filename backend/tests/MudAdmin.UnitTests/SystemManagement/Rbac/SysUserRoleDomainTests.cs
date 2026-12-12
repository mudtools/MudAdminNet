using NSubstitute;
using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Security;
using MudAdmin.Api.Contracts.Translation;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.SystemManagement.Rbac;

/// <summary>用户/角色/公告领域不变量测试。</summary>
public class SysUserRoleDomainTests
{
    [Fact]
    public void 用户账号长度应受限()
    {
        Assert.Throws<DomainException>(() => SysUser.Create("a", "张三", null, null, null, null, null, null,
            "hash", null, null));
        Assert.Throws<DomainException>(() => SysUser.Create(new string('u', 31), "张三", null, null, null, null,
            null, null, "hash", null, null));
    }

    [Fact]
    public void 用户停用与启用应幂等()
    {
        var user = SysUser.Create("zhangsan", "张三", null, null, null, null, null, null, "hash", null, null);
        user.Disable();
        user.Disable();
        Assert.True(user.IsDisabled);

        user.Enable();
        Assert.False(user.IsDisabled);
    }

    [Fact]
    public void 重置密码应拒绝空哈希()
    {
        var user = SysUser.Create("zhangsan", "张三", null, null, null, null, null, null, "hash", null, null);
        Assert.Throws<DomainException>(() => user.ResetPassword("  "));
        user.ResetPassword("new-hash");
        Assert.Equal("new-hash", user.Password);
    }

    [Fact]
    public void 角色数据范围非法应违例()
    {
        var role = SysRole.Create("普通角色", "common", 1, "1", true, true, SystemConstants.Normal, null);
        Assert.Throws<DomainException>(() => role.UpdateDataScopeSettings("9", null));

        role.UpdateDataScopeSettings("2", false);
        role.UpdateMenuSettings(false);
        Assert.Equal("2", role.DataScope);
        Assert.False(role.MenuCheckStrictly);
        Assert.False(role.DeptCheckStrictly);
    }

    [Fact]
    public void 公告标题必填且限长()
    {
        Assert.Throws<DomainException>(() => SysNotice.Create(" ", "1", null, null, null));
        var tooLong = new string('告', SysNotice.MaxNoticeTitleLength + 1);
        Assert.Throws<DomainException>(() => SysNotice.Create(tooLong, "1", null, null, null));

        var notice = SysNotice.Create("停服公告", "1", "内容", null, null);
        Assert.Equal("0", notice.Status);
    }
}
