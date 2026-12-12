using System.Linq.Expressions;

using FreeSql;

using NSubstitute;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Directories;
using MudAdmin.Platform.Notifications;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.UnitTests.Identity.Session;

public class ClientPolicyReaderRaceTests
{
    [Fact]
    public async Task 回填与失效必须持有同键锁且失效后不得残留旧值()
    {
        var cacheKey = CacheConstants.SysClientKey + "app";
        var cache = Substitute.For<ICacheStore>();
        cache.GetAsync<ClientPolicy?>(cacheKey, Arg.Any<CancellationToken>()).Returns((ClientPolicy?)null);
        var firstRead = new TaskCompletionSource<SysClient>(TaskCreationOptions.RunContinuationsAsynchronously);
        var fsql = Substitute.For<IFreeSql>();
        var select = Substitute.For<ISelect<SysClient>>();
        fsql.Select<SysClient>().Returns(select);
        select.Where(Arg.Any<Expression<Func<SysClient, bool>>>()).Returns(select);
        select.FirstAsync(Arg.Any<CancellationToken>()).Returns(firstRead.Task);
        var distributedLock = new ControlledLock();
        var reader = new ClientPolicyReader(fsql, cache, distributedLock);

        var readTask = reader.GetAsync("app");
        await distributedLock.FirstEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var invalidateTask = reader.InvalidateAsync("app");
        Assert.False(invalidateTask.IsCompleted);
        await cache.DidNotReceive().SetAsync(Arg.Any<string>(), Arg.Any<ClientPolicy>(), Arg.Any<TimeSpan?>(),
            Arg.Any<CancellationToken>());

        distributedLock.Release();
        firstRead.SetResult(null!);
        await Task.WhenAll(readTask, invalidateTask);

        Assert.Null(await readTask);
        await cache.Received(1).RemoveAsync(cacheKey, Arg.Any<CancellationToken>());
        Assert.True(distributedLock.TakeCount >= 2);
        Assert.Equal(2, distributedLock.ReleaseCount);
        await cache.DidNotReceive().SetAsync(Arg.Any<string>(), Arg.Any<ClientPolicy>(), Arg.Any<TimeSpan?>(),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("admin", "MudAdmin.net 管理端")]
    [InlineData("biz", "MudAdmin.net 业务平台端")]
    [InlineData("app", "MudAdmin.net APP端")]
    [InlineData("custom", "custom")]
    public async Task 客户端策略应使用统一品牌显示名(string clientKey, string expectedName)
    {
        var clientId = $"mud-{clientKey}-2026";
        var cache = Substitute.For<ICacheStore>();
        cache.GetAsync<ClientPolicy?>(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns((ClientPolicy?)null);
        var fsql = Substitute.For<IFreeSql>();
        var select = Substitute.For<ISelect<SysClient>>();
        fsql.Select<SysClient>().Returns(select);
        select.Where(Arg.Any<Expression<Func<SysClient, bool>>>()).Returns(select);
        select.FirstAsync(Arg.Any<CancellationToken>()).Returns(new SysClient
        {
            ClientId = clientId,
            ClientKey = clientKey
        });
        var reader = new ClientPolicyReader(fsql, cache, new ControlledLock());

        var policy = await reader.GetAsync(clientId);

        Assert.NotNull(policy);
        Assert.Equal(expectedName, policy.Name);
    }

    [Fact]
    public async Task 缓存读取异常必须上抛以保留FailOpen语义()
    {
        var failure = new InvalidOperationException("缓存暂时不可用");
        var cache = Substitute.For<ICacheStore>();
        cache.GetAsync<ClientPolicy?>(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<ClientPolicy?>(failure));
        var reader = new ClientPolicyReader(Substitute.For<IFreeSql>(), cache, new ControlledLock());

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => reader.GetAsync("app"));

        Assert.Same(failure, error);
    }

    [Fact]
    public async Task 策略事件应逐个幂等清除新旧客户端缓存()
    {
        var invalidator = Substitute.For<IClientPolicyCacheInvalidator>();
        var handler = new SysClientPolicyChangedNotificationHandler(invalidator);

        await handler.Handle(new SysClientPolicyChangedEvent(["old", "new", "old"]), CancellationToken.None);

        await invalidator.Received(1).InvalidateAsync("old", Arg.Any<CancellationToken>());
        await invalidator.Received(1).InvalidateAsync("new", Arg.Any<CancellationToken>());
    }

    [Fact]
    public void 删除标记应产生提交后策略事件()
    {
        var client = SysClient.Create("app", "key", "secret", null, ["password"], null, null, null, null, null,
            null, null, null);
        client.ClearDomainEvents();

        client.MarkDeleted();

        Assert.Equal(["app"], Assert.IsType<SysClientPolicyChangedEvent>(Assert.Single(client.DomainEvents)).ClientIds);
    }

    private sealed class ControlledLock : IDistributedLock
    {
        private int _busy;
        private string? _token;
        public TaskCompletionSource FirstEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int TakeCount { get; private set; }
        public int ReleaseCount { get; private set; }

        public Task<bool> LockTakeAsync(string key, string token, TimeSpan expiry, CancellationToken ct = default)
        {
            TakeCount++;
            ct.ThrowIfCancellationRequested();
            if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
            {
                return Task.FromResult(false);
            }
            _token = token;
            if (TakeCount == 1)
            {
                FirstEntered.TrySetResult();
            }
            return Task.FromResult(true);
        }

        public Task<bool> LockReleaseAsync(string key, string token, CancellationToken ct = default)
        {
            ReleaseCount++;
            if (_token == token)
            {
                Volatile.Write(ref _busy, 0);
                _token = null;
                return Task.FromResult(true);
            }
            return Task.FromResult(false);
        }

        public void Release()
        {
            if (Interlocked.CompareExchange(ref _busy, 0, 1) == 0)
            {
                return;
            }
            _token = null;
        }
    }
}