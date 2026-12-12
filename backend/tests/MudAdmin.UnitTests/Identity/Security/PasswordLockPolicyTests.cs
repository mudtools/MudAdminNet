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

/// <summary>密码错误计数与账号锁定测试（对齐源端 SysPasswordService 语义）。</summary>
public class PasswordLockPolicyTests
{
    [Fact]
    public async Task 锁定键存在时应拒绝登录()
    {
        var cache = Substitute.For<ICacheStore>();
        cache.ExistsAsync(CacheConstants.PwdErrLockKey + "admin", Arg.Any<CancellationToken>())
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

        await cache.Received(1).SetAsync(CacheConstants.PwdErrLockKey + "admin", "1",
            Arg.Is<TimeSpan?>(t => t == TimeSpan.FromMinutes(10)), Arg.Any<CancellationToken>());
        await cache.Received(1).RemoveAsync(CacheConstants.PwdErrCntKey + "admin", Arg.Any<CancellationToken>());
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
