using System.Reflection;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Caching.Redis;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

using StackExchange.Redis;

namespace MudAdmin.UnitTests;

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
        var multiplexer = LazyConnection.Create(() => first);

        _ = multiplexer.GetSubscriber();
        Assert.True(firstState.Invoked);

        Assert.True(LazyConnection.TryReload(multiplexer, () => second, TimeSpan.Zero));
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
        using var services = new ServiceCollection().BuildServiceProvider();
        using var reloader = new RedisConnectionReloader(monitor, services,
            NullLogger<RedisConnectionReloader>.Instance);

        Assert.False(reloader.IsConfigured);
        Assert.False(await reloader.ReloadAsync());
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
