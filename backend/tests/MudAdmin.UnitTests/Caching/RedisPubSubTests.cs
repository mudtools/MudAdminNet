using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Caching.Redis;

using NSubstitute;

using StackExchange.Redis;

namespace MudAdmin.UnitTests.Caching;

public sealed class RedisPubSubTests
{
    [Fact]
    public async Task 重连后应按登记表重新订阅且同频道不累积处理机()
    {
        var first = Substitute.For<ISubscriber>();
        var second = Substitute.For<ISubscriber>();
        var connection = Substitute.For<IConnectionMultiplexer>();
        connection.GetSubscriber().Returns(first, second);
        var bus = new RedisPubSub(new Lazy<IConnectionMultiplexer>(() => connection), NullLogger<RedisPubSub>.Instance);
        var channel = RedisChannel.Literal("topic");

        await bus.SubscribeAsync("topic", (_, _) => Task.CompletedTask);
        await bus.SubscribeAsync("topic", (_, _) => Task.CompletedTask);
        await bus.OnConnectionSwappedAsync(CancellationToken.None);

        first.Received(2).Unsubscribe(channel);
        first.Received(2).Subscribe(channel, Arg.Any<Action<RedisChannel, RedisValue>>());
        first.Received(1).UnsubscribeAll();
        second.Received(1).Unsubscribe(channel);
        second.Received(1).Subscribe(channel, Arg.Any<Action<RedisChannel, RedisValue>>());
    }

    [Fact]
    public async Task 同频道重连后只投递给最新处理机()
    {
        var first = Substitute.For<ISubscriber>();
        var second = Substitute.For<ISubscriber>();
        var connection = Substitute.For<IConnectionMultiplexer>();
        connection.GetSubscriber().Returns(first, second);
        var bus = new RedisPubSub(new Lazy<IConnectionMultiplexer>(() => connection), NullLogger<RedisPubSub>.Instance);
        var channel = RedisChannel.Literal("topic");
        var firstCallbacks = new List<Action<RedisChannel, RedisValue>>();
        var secondCallbacks = new List<Action<RedisChannel, RedisValue>>();
        first.When(subscriber => subscriber.Subscribe(channel, Arg.Any<Action<RedisChannel, RedisValue>>()))
            .Do(call => firstCallbacks.Add(call.Arg<Action<RedisChannel, RedisValue>>()));
        second.When(subscriber => subscriber.Subscribe(channel, Arg.Any<Action<RedisChannel, RedisValue>>()))
            .Do(call => secondCallbacks.Add(call.Arg<Action<RedisChannel, RedisValue>>()));
        var oldHandlerCalled = false;
        var latestDelivery = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await bus.SubscribeAsync("topic", (_, _) =>
        {
            oldHandlerCalled = true;
            return Task.CompletedTask;
        });
        await bus.SubscribeAsync("topic", (_, _) =>
        {
            latestDelivery.TrySetResult();
            return Task.CompletedTask;
        });

        Assert.Equal(2, firstCallbacks.Count);
        firstCallbacks[^1](channel, "one");
        await latestDelivery.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(oldHandlerCalled);

        latestDelivery = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await bus.OnConnectionSwappedAsync(CancellationToken.None);
        var latest = Assert.Single(secondCallbacks);
        latest(channel, "two");
        await latestDelivery.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(oldHandlerCalled);
    }
}
