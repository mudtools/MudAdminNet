using NSubstitute;

using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Context;
using RuoYi.Application.System;
using RuoYi.Application.System.Ports;
using RuoYi.Domain.System;
using RuoYi.Infrastructure.Identity;
using RuoYi.SharedKernel.Constants;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.UnitTests;

/// <summary>密码错误计数与账号锁定测试（W6/B8，对齐源端 SysPasswordService 语义）。</summary>
public class PasswordLockPolicyTests
{
    [Fact]
    public async Task 锁定键存在时应拒绝登录()
    {
        var cache = Substitute.For<ICacheStore>();
        cache.ExistsAsync(CacheConstants.PWD_ERR_LOCK_KEY + "admin", Arg.Any<CancellationToken>())
            .Returns(true);
        var policy = new PasswordLockPolicy(cache);

        var ex = await Assert.ThrowsAsync<UserException>(async () =>
            await policy.EnsureNotLockedAsync("admin", 5, 10, CancellationToken.None));

        Assert.Equal("密码输入错误5次，帐户锁定10分钟", ex.Message);
    }

    [Fact]
    public async Task 锁定键不存在时应放行()
    {
        var cache = Substitute.For<ICacheStore>();
        cache.ExistsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(false);
        var policy = new PasswordLockPolicy(cache);

        await policy.EnsureNotLockedAsync("admin", 5, 10, CancellationToken.None);
    }

    [Fact]
    public async Task 失败递增未达阈值不应写锁定键()
    {
        var cache = Substitute.For<ICacheStore>();
        cache.IncrementAsync(Arg.Any<string>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>()).Returns(3);
        var policy = new PasswordLockPolicy(cache);

        await policy.RecordFailureAsync("admin", 5, 10, CancellationToken.None);

        await cache.DidNotReceive().SetAsync(Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 失败递增达阈值应写锁定键并清计数键()
    {
        var cache = Substitute.For<ICacheStore>();
        cache.IncrementAsync(Arg.Any<string>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>()).Returns(5);
        var policy = new PasswordLockPolicy(cache);

        await policy.RecordFailureAsync("admin", 5, 10, CancellationToken.None);

        await cache.Received(1).SetAsync(CacheConstants.PWD_ERR_LOCK_KEY + "admin", "1",
            Arg.Is<TimeSpan?>(t => t == TimeSpan.FromMinutes(10)), Arg.Any<CancellationToken>());
        await cache.Received(1).RemoveAsync(CacheConstants.PWD_ERR_CNT_KEY + "admin", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 用户名为空时应跳过锁定检查与计数()
    {
        var cache = Substitute.For<ICacheStore>();
        var policy = new PasswordLockPolicy(cache);

        await policy.EnsureNotLockedAsync(null, 5, 10, CancellationToken.None);
        await policy.RecordFailureAsync("", 5, 10, CancellationToken.None);

        await cache.DidNotReceive().ExistsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await cache.DidNotReceive().IncrementAsync(Arg.Any<string>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>());
    }
}

/// <summary>解锁用户 Handler 测试（W6/B8：双键清理 + 越权收口）。</summary>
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
            await handler.Handle(new UnlockSysUserCommand(SystemConstants.SUPER_ADMIN_USER_ID),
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

        await cache.Received(1).RemoveAsync(CacheConstants.PWD_ERR_CNT_KEY + "zhangsan", Arg.Any<CancellationToken>());
        await cache.Received(1).RemoveAsync(CacheConstants.PWD_ERR_LOCK_KEY + "zhangsan", Arg.Any<CancellationToken>());
    }
}