using NSubstitute;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Application.System;
using MudAdmin.Application.Monitor;
using MudAdmin.Identity;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

using MudAdmin.UnitTests.Testing;

namespace MudAdmin.UnitTests.SystemManagement.Logging;

/// <summary>账号解锁命令测试：同时清理锁定键与失败计数键，空白账号拒绝，解锁后锁定策略放行。</summary>
public sealed class UnlockLoginAccountCommandHandlerTests
{
    [Fact]
    public async Task 解锁应同时清除锁定键与计数键()
    {
        var cache = Substitute.For<ICacheStore>();
        var handler = new UnlockLoginAccountCommandHandler(cache);

        await handler.Handle(new UnlockLoginAccountCommand("tester"), CancellationToken.None);

        await cache.Received(1).RemoveAsync(CacheConstants.PwdErrLockKey + "tester", Arg.Any<CancellationToken>());
        await cache.Received(1).RemoveAsync(CacheConstants.PwdErrCntKey + "tester", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 重复解锁应幂等无副作用()
    {
        var cache = new MemoryCacheStore();
        var handler = new UnlockLoginAccountCommandHandler(cache);
        await cache.SetAsync(CacheConstants.PwdErrLockKey + "tester", "1", TimeSpan.FromMinutes(10));
        await cache.SetAsync(CacheConstants.PwdErrCntKey + "tester", "3", TimeSpan.FromMinutes(10));

        await handler.Handle(new UnlockLoginAccountCommand("tester"), CancellationToken.None);
        await handler.Handle(new UnlockLoginAccountCommand("tester"), CancellationToken.None);

        Assert.False(await cache.ExistsAsync(CacheConstants.PwdErrLockKey + "tester"));
        Assert.False(await cache.ExistsAsync(CacheConstants.PwdErrCntKey + "tester"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task 空白账号解锁应拒绝且不删除任何键(string? userName)
    {
        var cache = Substitute.For<ICacheStore>();
        var handler = new UnlockLoginAccountCommandHandler(cache);

        await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UnlockLoginAccountCommand(userName!), CancellationToken.None));

        await cache.DidNotReceive().RemoveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 解锁后锁定策略应放行登录()
    {
        var cache = new MemoryCacheStore();
        var lockPolicy = new PasswordLockPolicy(cache);
        await lockPolicy.RecordFailureAsync("tester", 1, 10);
        await Assert.ThrowsAsync<UserException>(async () =>
            await lockPolicy.EnsureNotLockedAsync("tester", 1, 10));

        await new UnlockLoginAccountCommandHandler(cache)
            .Handle(new UnlockLoginAccountCommand("tester"), CancellationToken.None);

        await lockPolicy.EnsureNotLockedAsync("tester", 1, 10);
    }
}
