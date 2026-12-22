using System.Reflection;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Caching.Redis;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

using StackExchange.Redis;

namespace MudAdmin.UnitTests.Caching;

/// <summary>
/// Redis 连接热替换（安装完成后免重启生效的关键）：
/// 1) 懒连接代理换工厂后指向新连接，并关闭旧连接；
/// 2) 未配置连接串时热替换返回 false（由安装向导降级为"需重启"），不抛异常。
/// </summary>
public sealed class RedisConnectionReloadTests
{
    [Fact]
    public void 替换连接工厂后应指向新连接并释放旧连接()
    {
        var (first, firstState) = CreateStub("first");
        var (second, secondState) = CreateStub("second");
        var multiplexer = LazyConnection.Create(() => new LazyConnection.LazyConnectionTarget(first, 0));

        _ = multiplexer.GetSubscriber();
        Assert.True(firstState.Invoked);

        Assert.True(LazyConnection.TryReload(multiplexer,
            new LazyConnection.LazyConnectionTarget(second, 1), TimeSpan.Zero));
        Assert.True(firstState.Disposed);

        // 换工厂后下一次访问必须落到新连接（旧连接已释放，仍指旧连接会直接失败）
        _ = multiplexer.GetSubscriber();
        Assert.True(secondState.Invoked);
        Assert.False(secondState.Disposed);
    }

    [Fact]
    public async Task 未配置缓存连接时热替换应返回false()
    {
        var monitor = Substitute.For<IOptionsMonitor<RedisOptions>>();
        monitor.CurrentValue.Returns(new RedisOptions());
        IEnumerable<IConnectionSwappedHandler> handlers = [];
        using var reloader = new RedisConnectionReloader(monitor, handlers,
            NullLogger<RedisConnectionReloader>.Instance);

        Assert.False(reloader.IsConfigured);
        Assert.False((await reloader.ReloadAsync()).Success);
    }

    [Fact]
    public async Task 热替换应建连并探活同一目标快照()
    {
        var current = new RedisOptions { Configuration = "first:6379", Database = 1 };
        var monitor = Substitute.For<IOptionsMonitor<RedisOptions>>();
        monitor.CurrentValue.Returns(_ => current);
        IEnumerable<IConnectionSwappedHandler> handlers = [];
        var connection = CreateConnection();
        RedisOptions? captured = null;
        using var reloader = new RedisConnectionReloader(monitor, handlers,
            NullLogger<RedisConnectionReloader>.Instance, options =>
            {
                captured = options;
                return connection.Connection;
            });

        Assert.True((await reloader.ReloadAsync()).Success);

        Assert.NotNull(captured);
        Assert.Equal(1, captured.Database);
        Assert.Equal([1], connection.State.PingedDatabases);
        Assert.Same(connection.Database, LazyConnection.GetDatabase(reloader.Connection, 99));
    }

    [Fact]
    public async Task 配置在建连期间变化时不应记录错误目标()
    {
        var current = new RedisOptions { Configuration = "first:6379", Database = 1 };
        var monitor = Substitute.For<IOptionsMonitor<RedisOptions>>();
        monitor.CurrentValue.Returns(_ => current);
        IEnumerable<IConnectionSwappedHandler> handlers = [];
        var first = CreateConnection();
        var second = CreateConnection();
        using var reloader = new RedisConnectionReloader(monitor, handlers,
            NullLogger<RedisConnectionReloader>.Instance, options =>
            {
                if (options.Database == 1)
                {
                    current = new RedisOptions { Configuration = "second:6379", Database = 2 };
                    return first.Connection;
                }

                return second.Connection;
            });

        Assert.False((await reloader.ReloadAsync()).Success);
        Assert.Equal([1], first.State.PingedDatabases);
        Assert.Same(first.Database, LazyConnection.GetDatabase(reloader.Connection, 99));

        Assert.True((await reloader.ReloadAsync()).Success);
        Assert.Equal([2], second.State.PingedDatabases);
        Assert.Same(second.Database, LazyConnection.GetDatabase(reloader.Connection, 99));
    }

    [Fact]
    public async Task 新连接探活失败时应保留旧连接并释放未采用的连接()
    {
        var current = new RedisOptions { Configuration = "first:6379", Database = 0 };
        var monitor = Substitute.For<IOptionsMonitor<RedisOptions>>();
        monitor.CurrentValue.Returns(_ => current);
        IEnumerable<IConnectionSwappedHandler> handlers = [];
        var first = CreateConnection();
        var second = CreateConnection();
        second.Database.PingAsync(Arg.Any<CommandFlags>())
            .Returns<Task<TimeSpan>>(_ => throw new InvalidOperationException("test"));
        using var reloader = new RedisConnectionReloader(monitor, handlers,
            NullLogger<RedisConnectionReloader>.Instance, options =>
                options.Database == 0 ? first.Connection : second.Connection);
        _ = LazyConnection.GetDatabase(reloader.Connection, 0);

        current = new RedisOptions { Configuration = "second:6379", Database = 1 };
        Assert.False((await reloader.ReloadAsync()).Success);

        Assert.Same(first.Database, LazyConnection.GetDatabase(reloader.Connection, 0));
        second.Connection.Received(1).Dispose();
    }

    [Fact]
    public async Task 重连处理器失败后同配置重试应只补处理器不重复建连()
    {
        var current = new RedisOptions { Configuration = "first:6379", Database = 0 };
        var monitor = Substitute.For<IOptionsMonitor<RedisOptions>>();
        monitor.CurrentValue.Returns(_ => current);
        var handler = Substitute.For<IConnectionSwappedHandler>();
        handler.OnConnectionSwappedAsync(Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        IEnumerable<IConnectionSwappedHandler> handlers = [handler];
        var connections = new Queue<IConnectionMultiplexer>();
        for (var i = 0; i < 2; i++)
        {
            connections.Enqueue(CreateConnection().Connection);
        }
        var connectCalls = 0;
        using var reloader = new RedisConnectionReloader(monitor, handlers,
            NullLogger<RedisConnectionReloader>.Instance, _ =>
            {
                connectCalls++;
                return connections.Dequeue();
            });

        Assert.True((await reloader.ReloadAsync()).Success);
        current = new RedisOptions { Configuration = "second:6379", Database = 1 };
        handler.OnConnectionSwappedAsync(Arg.Any<CancellationToken>())
            .Returns<Task>(_ => throw new InvalidOperationException("test"));
        var degraded = await reloader.ReloadAsync();
        Assert.False(degraded.Success);
        // 连接已切换、只是订阅处理器未就绪：调用方应据此提示"自愈中"而不是"需重启"
        Assert.Equal(RedisReloadPhase.ConnectionReady, degraded.Phase);
        handler.OnConnectionSwappedAsync(Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        Assert.True((await reloader.ReloadAsync()).Success);
        Assert.True((await reloader.ReloadAsync()).Success);

        Assert.Equal(2, connectCalls);
        Assert.Empty(connections);
        await handler.Received(3).OnConnectionSwappedAsync(Arg.Any<CancellationToken>());
    }

    private static (IConnectionMultiplexer Connection, IDatabase Database, ConnectionState State)
        CreateConnection()
    {
        var state = new ConnectionState();
        var database = Substitute.For<IDatabase>();
        database.PingAsync(Arg.Any<CommandFlags>()).Returns(_ =>
        {
            state.PingedDatabases.Add(state.LastDatabase);
            return Task.FromResult(TimeSpan.Zero);
        });
        var connection = Substitute.For<IConnectionMultiplexer>();
        connection.GetDatabase(Arg.Any<int>()).Returns(call =>
        {
            state.LastDatabase = call.Arg<int>();
            return database;
        });
        return (connection, database, state);
    }

    private sealed class ConnectionState
    {
        public int LastDatabase { get; set; }

        public List<int> PingedDatabases { get; } = [];
    }
    private static (IConnectionMultiplexer Multiplexer, StubState State) CreateStub(string name)
    {
        var state = new StubState { Name = name };
        var proxy = DispatchProxy.Create<IConnectionMultiplexer, StubMultiplexerProxy>();
        ((StubMultiplexerProxy)(object)proxy).State = state;
        return (proxy, state);
    }

    private sealed class StubState
    {
        public string Name { get; init; } = string.Empty;

        public bool Disposed { get; set; }

        public bool Invoked { get; set; }
    }

    // DispatchProxy 的代理基类必须可继承（生成类型从本类派生），不能声明为 sealed
#pragma warning disable CA1852
    private class StubMultiplexerProxy : DispatchProxy
    {
        public StubState State { get; set; } = new();

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.Name switch
            {
                "get_ClientName" => State.Name,
                "get_IsConnected" => !State.Disposed,
                "Dispose" => MarkDisposed(),
                _ => MarkInvoked()
            };

        private object? MarkDisposed()
        {
            State.Disposed = true;
            return null;
        }

        private object? MarkInvoked()
        {
            State.Invoked = true;
            return null;
        }
    }
#pragma warning restore CA1852
}
