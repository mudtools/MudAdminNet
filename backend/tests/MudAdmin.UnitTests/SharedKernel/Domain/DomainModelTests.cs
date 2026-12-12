using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.UnitTests.SharedKernel.Domain;

/// <summary>
/// 领域层单元测试：不变量、幂等、领域事件、状态流转（不依赖 ORM/数据库）。
/// 模块聚合用例随模块走（tests/MudAdmin.Modules.Demo.Tests）。
/// </summary>
public class DomainModelTests
{
    [Fact]
    public void 停用启用应幂等()
    {
        var user = new SysUser { Status = SystemConstants.Normal };

        user.Disable();
        user.Disable();
        Assert.Equal(SystemConstants.Disable, user.Status);

        user.Enable();
        user.Enable();
        Assert.Equal(SystemConstants.Normal, user.Status);
    }

    [Fact]
    public void 记录登录应写入IP与时间()
    {
        var user = new SysUser();
        var loginAt = new DateTime(2026, 11, 17, 10, 0, 0);

        user.RecordLogin("127.0.0.1", loginAt);

        Assert.Equal("127.0.0.1", user.LoginIp);
        Assert.Equal(loginAt, user.LoginDate);
    }
}
