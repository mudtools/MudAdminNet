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

/// <summary>状态归一化领域测试（W9-C1：非法状态值显式拒绝，杜绝"传任意值静默启用"）。</summary>
public class SysStatusNormalizationTests
{
    [Fact]
    public void 角色非法状态值应抛领域异常()
    {
        var role = SysRole.Create("普通角色", "common", 2, "1", true, true, SystemConstants.Normal, null);

        Assert.Throws<DomainException>(() => role.ChangeStatus("abc"));
    }

    [Fact]
    public void 用户非法状态值应抛领域异常()
    {
        var user = SysUser.Create("zhangsan", "张三", null, "sys_user", null, null, "0", null, "hash",
            SystemConstants.Normal, null);

        Assert.Throws<DomainException>(() => user.ChangeStatus("abc"));
    }

    [Theory]
    [InlineData(SystemConstants.Normal)]
    [InlineData(SystemConstants.Disable)]
    public void 合法状态值应正常流转(string status)
    {
        var role = SysRole.Create("普通角色", "common", 2, "1", true, true, SystemConstants.Normal, null);
        role.ChangeStatus(status);
        Assert.Equal(status, role.Status);

        var user = SysUser.Create("zhangsan", "张三", null, "sys_user", null, null, "0", null, "hash",
            SystemConstants.Normal, null);
        user.ChangeStatus(status);
        Assert.Equal(status, user.Status);
    }
}
