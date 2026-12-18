using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Push;
using MudAdmin.Caching.Redis;
using MudAdmin.Platform.Integration.Mqtt;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.IntegrationTests.Dispose;

/// <summary>
/// 单实例多接口别名的释放幂等：同一实例被多个服务类型描述符转发时，容器按描述符逐个登记释放，
/// 停机可能多次调用 Dispose/DisposeAsync。此类单例的释放必须幂等，否则第二个描述符释放即抛异常。
/// </summary>
[Trait("Category", "Component")]
public sealed class MultiAliasDisposeTests
{
    [Fact]
    public void Sse会话管理器多次释放不应抛异常()
    {
        var provider = new ServiceCollection().AddOptions().BuildServiceProvider();
        using (provider)
        {
            var manager = new SseSessionManager(
                Substitute.For<MudAdmin.Api.Contracts.Caching.IPubSubBus>(),
                Options.Create(new PushOptions()),
                Options.Create(new RedisOptions()),
                provider.GetRequiredService<IServiceScopeFactory>(),
                TimeProvider.System,
                NullLogger<SseSessionManager>.Instance);

            manager.Dispose();
            manager.Dispose();
        }
    }

    [Fact]
    public async Task MQTT连接多次异步释放不应抛异常()
    {
        var connection = new MqttConnection(
            Options.Create(new MqttOptions()), NullLogger<MqttConnection>.Instance);

        await connection.DisposeAsync();
        await connection.DisposeAsync();
    }

    [Fact]
    public void Redis连接代理多次释放不应抛异常()
    {
        var provider = new ServiceCollection().AddOptions().BuildServiceProvider();
        using (provider)
        {
            var reloader = new RedisConnectionReloader(
                provider.GetRequiredService<IOptionsMonitor<RedisOptions>>(),
                provider,
                NullLogger<RedisConnectionReloader>.Instance);

            reloader.Dispose();
            reloader.Dispose();
        }
    }
}
