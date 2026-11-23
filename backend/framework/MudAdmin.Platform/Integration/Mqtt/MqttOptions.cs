namespace MudAdmin.Platform.Integration.Mqtt;

/// <summary>
/// MQTT 客户端配置（对应源 mica-mqtt 客户端配置 + @MqttClientSubscribe 订阅声明）：
/// 默认关闭（Enabled=false），避免开发环境无 broker 时连接失败刷屏；
/// 生产开启后按 <see cref="Subscriptions"/> 建立订阅，断线由客户端按 <see cref="ReconnectDelaySeconds"/> 自动重连。
/// </summary>
public sealed class MqttOptions
{
    /// <summary>是否启用 MQTT 客户端（false 时不建立连接、发布直接返回 false）</summary>
    public bool Enabled { get; set; }

    /// <summary>broker 地址</summary>
    public string Host { get; set; } = "127.0.0.1";

    /// <summary>broker 端口</summary>
    public int Port { get; set; } = 1883;

    /// <summary>客户端标识（集群多实例须唯一）</summary>
    public string ClientId { get; set; } = "mudadmin-net";

    /// <summary>用户名（可空）</summary>
    public string? UserName { get; set; }

    /// <summary>密码（可空）</summary>
    public string? Password { get; set; }

    /// <summary>心跳间隔（秒）</summary>
    public int KeepAliveSeconds { get; set; } = 60;

    /// <summary>MQTT5 CleanStart / MQTT3 CleanSession</summary>
    public bool CleanStart { get; set; } = true;

    /// <summary>断线重连间隔（秒）</summary>
    public int ReconnectDelaySeconds { get; set; } = 5;

    /// <summary>连接超时（秒）</summary>
    public int ConnectTimeoutSeconds { get; set; } = 10;

    /// <summary>启动时自动订阅的主题（Qos：0/1/2，默认 0）</summary>
    public IList<MqttSubscription> Subscriptions { get; set; } = [];
}

/// <summary>MQTT 订阅声明（对应源 @MqttClientSubscribe）</summary>
public sealed class MqttSubscription
{
    /// <summary>主题过滤器（支持 + 与 # 通配）</summary>
    public string Topic { get; set; } = string.Empty;

    /// <summary>QoS 等级（0/1/2）</summary>
    public int Qos { get; set; }
}