namespace MudAdmin.SharedKernel.Options;

/// <summary>
/// RabbitMQ 广播路由配置（Scheduling:Broadcast 节，生产替换进程内路由）。
/// fanout exchange + 每实例唯一队列：exchange 不保存消息，队列绑定后各实例各收一份。
/// </summary>
public sealed class BroadcastRabbitMqOptions
{
    /// <summary>广播传输方式：InProcess（单机直发，开发默认）/ RabbitMQ（生产 fanout）</summary>
    public string Transport { get; set; } = "InProcess";

    /// <summary>RabbitMQ 主机（Transport=RabbitMQ 时必填；留空或回环地址由启动自检拒绝）</summary>
    public string HostName { get; set; } = "";

    /// <summary>端口</summary>
    public int Port { get; set; } = 5672;

    /// <summary>虚拟主机</summary>
    public string VirtualHost { get; set; } = "/";

    /// <summary>用户名</summary>
    public string UserName { get; set; } = "guest";

    /// <summary>密码</summary>
    public string Password { get; set; } = "guest";

    /// <summary>fanout exchange 名（广播任务共用）</summary>
    public string ExchangeName { get; set; } = "mudadmin.job.broadcast";

    /// <summary>每实例队列前缀（完整名 = {QueuePrefix}.{Scheduling:InstanceId}）</summary>
    public string QueuePrefix { get; set; } = "mudadmin.job.broadcast";

    /// <summary>断线重连间隔（秒；startup 时同样生效）</summary>
    public int ReconnectIntervalSeconds { get; set; } = 10;

    /// <summary>是否使用 RabbitMQ 传输（忽略大小写）</summary>
    public bool UseRabbitMq => string.Equals(Transport, "RabbitMQ", StringComparison.OrdinalIgnoreCase);
}
