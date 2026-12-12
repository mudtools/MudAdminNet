using NSubstitute;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Identity;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.Identity.Security;

/// <summary>解锁用户 Handler 测试（双键清理 + 越权收口）。</summary>
public class UnlockSysUserCommandHandlerTests
{
    private static ICurrentUser AdminUser()
    {
        var user = Substitute.For<ICurrentUser>();
        user.IsAdmin.Returns(true);
        return user;
    }

    private static ICurrentUser NormalUser()
    {
        var user = Substitute.For<ICurrentUser>();
        user.IsAdmin.Returns(false);
        return user;
    }

    [Fact]
    public async Task 解锁超管用户应拒绝()
    {
        var repository = Substitute.For<ISysUserRepository>();
        var handler = new UnlockSysUserCommandHandler(repository, AdminUser(), Substitute.For<ICacheStore>());

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UnlockSysUserCommand(SystemConstants.SuperAdminUserId),
                CancellationToken.None));

        Assert.Equal("不允许操作超级管理员用户", ex.Message);
    }

    [Fact]
    public async Task 非超管解锁不可见用户应拒绝()
    {
        var repository = Substitute.For<ISysUserRepository>();
        repository.IsVisibleAsync(9L, Arg.Any<CancellationToken>()).Returns(false);
        var handler = new UnlockSysUserCommandHandler(repository, NormalUser(), Substitute.For<ICacheStore>());

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UnlockSysUserCommand(9), CancellationToken.None));

        Assert.Equal("没有权限访问用户数据！", ex.Message);
    }

    [Fact]
    public async Task 解锁应清空计数键与锁定键()
    {
        var repository = Substitute.For<ISysUserRepository>();
        repository.GetAsync(9L, Arg.Any<CancellationToken>())
            .Returns(new SysUser { UserId = 9, UserName = "zhangsan" });
        var cache = Substitute.For<ICacheStore>();
        var handler = new UnlockSysUserCommandHandler(repository, AdminUser(), cache);

        await handler.Handle(new UnlockSysUserCommand(9), CancellationToken.None);

        await cache.Received(1).RemoveAsync(CacheConstants.PwdErrCntKey + "zhangsan", Arg.Any<CancellationToken>());
        await cache.Received(1).RemoveAsync(CacheConstants.PwdErrLockKey + "zhangsan", Arg.Any<CancellationToken>());
    }
}
