namespace MudAdmin.Api.Contracts.Mqtt;

/// <summary>
/// MQTT 发布端口（对应源 mica-mqtt <c>MqttClientTemplate</c>）：跨模块发消息的唯一入口。
/// 实现位于 Infrastructure（MQTTnet 客户端）；未启用或未连接时返回 false，由调用方决定是否报错。
/// </summary>
public interface IMqttPublisher
{
    /// <summary>客户端当前是否已连接</summary>
    bool IsConnected { get; }

    /// <summary>发布一条 UTF-8 文本消息；未启用/未连接/发布失败返回 false</summary>
    Task<bool> PublishAsync(string topic, string payload, CancellationToken ct = default);
}