using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Options;

using MudAdmin.Caching.Redis;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

using StackExchange.Redis;

namespace MudAdmin.UnitTests.Caching;

public sealed class RedisDistributedCacheTests
{
    [Fact]
    public void 缓存库号变化后后续操作应使用新数据库对象()
    {
        var options = new RedisOptions { Configuration = "127.0.0.1:6379", Database = 0 };
        var monitor = Substitute.For<IOptionsMonitor<RedisOptions>>();
        monitor.CurrentValue.Returns(options);
        var connection = Substitute.For<IConnectionMultiplexer>();
        var first = Substitute.For<IDatabase>();
        var second = Substitute.For<IDatabase>();
        connection.GetDatabase(0).Returns(first);
        connection.GetDatabase(1).Returns(second);
        var cache = new RedisDistributedCache(connection, monitor);

        Assert.Null(cache.Get("key"));
        options.Database = 1;
        Assert.Null(cache.Get("key"));

        first.Received(1).StringGet("key");
        second.Received(1).StringGet("key");
        connection.DidNotReceive().GetDatabase(Arg.Is<int>(database => database > 1));
    }

    [Fact]
    public void 懒连接应使用连接自身的库号快照而非当前配置()
    {
        var options = new RedisOptions { Configuration = "127.0.0.1:6379", Database = 99 };
        var monitor = Substitute.For<IOptionsMonitor<RedisOptions>>();
        monitor.CurrentValue.Returns(options);
        var firstConnection = Substitute.For<IConnectionMultiplexer>();
        var secondConnection = Substitute.For<IConnectionMultiplexer>();
        var first = Substitute.For<IDatabase>();
        var second = Substitute.For<IDatabase>();
        firstConnection.GetDatabase(4).Returns(first);
        secondConnection.GetDatabase(5).Returns(second);
        var connection = LazyConnection.Create(() =>
            new LazyConnection.LazyConnectionTarget(firstConnection, 4));
        var cache = new RedisDistributedCache(connection, monitor);

        Assert.Null(cache.Get("key"));
        Assert.True(LazyConnection.TryReload(connection,
            new LazyConnection.LazyConnectionTarget(secondConnection, 5), TimeSpan.Zero));
        Assert.Null(cache.Get("key"));

        first.Received(1).StringGet("key");
        second.Received(1).StringGet("key");
        firstConnection.DidNotReceive().GetDatabase(99);
        secondConnection.DidNotReceive().GetDatabase(99);
    }

    [Fact]
    public async Task 异步写入与删除也应动态解析数据库()
    {
        var options = new RedisOptions { Configuration = "127.0.0.1:6379", Database = 2 };
        var monitor = Substitute.For<IOptionsMonitor<RedisOptions>>();
        monitor.CurrentValue.Returns(options);
        var connection = Substitute.For<IConnectionMultiplexer>();
        var database = Substitute.For<IDatabase>();
        connection.GetDatabase(2).Returns(database);
        database.StringSetAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan?>(), When.Always)
            .Returns(Task.FromResult(true));
        database.KeyDeleteAsync(Arg.Any<RedisKey>()).Returns(Task.FromResult(true));
        var cache = new RedisDistributedCache(connection, monitor);

        await cache.SetAsync("key", [1, 2, 3], new DistributedCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1)
        });
        options.Database = 3;
        var nextDatabase = Substitute.For<IDatabase>();
        connection.GetDatabase(3).Returns(nextDatabase);
        nextDatabase.KeyDeleteAsync("key").Returns(Task.FromResult(true));
        await cache.RemoveAsync("key");

        await database.Received(1).StringSetAsync("key", Arg.Any<RedisValue>(), Arg.Any<TimeSpan?>(), When.Always);
        await nextDatabase.Received(1).KeyDeleteAsync("key");
    }
}
