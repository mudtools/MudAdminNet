using RuoYi.Api.Contracts.Scheduling;
namespace RuoYi.Infrastructure.Scheduling;

/// <summary>
/// RabbitMQ 广播路由配置（Scheduling:Broadcast 节，生产替换进程内路由）。
/// fanout exchange + 每实例唯一队列：exchange 不保存消息，队列绑定后各实例各收一份。
/// </summary>
public sealed class BroadcastRabbitMqOptions
{
    /// <summary>RabbitMQ 主机</summary>
    public string HostName { get; set; } = "127.0.0.1";

    /// <summary>端口</summary>
    public int Port { get; set; } = 5672;

    /// <summary>虚拟主机</summary>
    public string VirtualHost { get; set; } = "/";

    /// <summary>用户名</summary>
    public string UserName { get; set; } = "guest";

    /// <summary>密码</summary>
    public string Password { get; set; } = "guest";

    /// <summary>fanout exchange 名（广播任务共用）</summary>
    public string ExchangeName { get; set; } = "ruoyi.job.broadcast";

    /// <summary>每实例队列前缀（完整名 = {QueuePrefix}.{Scheduling:InstanceId}）</summary>
    public string QueuePrefix { get; set; } = "ruoyi.job.broadcast";

    /// <summary>断线重连间隔（秒；startup 时同样生效）</summary>
    public int ReconnectIntervalSeconds { get; set; } = 10;
}