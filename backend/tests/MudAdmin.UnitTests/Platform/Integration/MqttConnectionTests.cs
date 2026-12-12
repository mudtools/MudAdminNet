using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Platform.Integration.IpLocation;
using MudAdmin.Platform.Integration.Mqtt;

namespace MudAdmin.UnitTests.Platform.Integration;

/// <summary>MQTT 客户端测试：未启用不建连、发布返回 false；配置项默认值与订阅声明可用。</summary>
public class MqttConnectionTests
{
    [Fact]
    public async Task 未启用时不建连且发布返回false()
    {
        await using var connection = new MqttConnection(
            Options.Create(new MqttOptions { Enabled = false }),
            NullLogger<MqttConnection>.Instance);

        await connection.StartAsync(CancellationToken.None);

        Assert.False(connection.IsConnected);
        Assert.False(await connection.PublishAsync("/test/client", "测试测试"));
    }

    [Fact]
    public async Task 已启用但未连接时发布返回false()
    {
        await using var connection = new MqttConnection(
            Options.Create(new MqttOptions { Enabled = true }),
            NullLogger<MqttConnection>.Instance);

        Assert.False(await connection.PublishAsync("/test/client", "测试测试"));
    }

    [Fact]
    public void 订阅声明默认QoS为0且支持通配主题()
    {
        var options = new MqttOptions
        {
            Subscriptions =
            [
                new MqttSubscription { Topic = "/test/#" },
                new MqttSubscription { Topic = "/qos1/#", Qos = 1 }
            ]
        };

        Assert.Equal(0, options.Subscriptions[0].Qos);
        Assert.Equal(1, options.Subscriptions[1].Qos);
    }
}
