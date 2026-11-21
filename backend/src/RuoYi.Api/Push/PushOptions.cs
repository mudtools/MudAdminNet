namespace RuoYi.Api.Push;

/// <summary>
/// 推送配置（对应源 MessageProperties，配置节 Message）。
/// 仅宿主持有（会话表依赖 HttpResponse），不改动 Contracts 端口面。
/// </summary>
public sealed class PushOptions
{
    /// <summary>
    /// 是否启用推送（对应源 message.enabled）。false 时：不订阅 Redis、不跑心跳、
    /// <c>IPushSessionManager</c> 保持空实现、SSE 端点直接返回业务错误（消息落库不受影响）。
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>SSE 心跳间隔（秒；对应源 message.heartbeat-interval）</summary>
    public long HeartbeatIntervalSeconds { get; set; } = 60;

    /// <summary>全局消息主题（对应源 MessageConstants.MESSAGE_TOPIC = global:message）</summary>
    public string Topic { get; set; } = "global:message";

    /// <summary>
    /// 单用户最大并发 SSE 连接数（0 = 不限）。超限时关闭该用户最早建立的连接（淘汰而非拒绝），
    /// 防止 Connection 耗尽（Kestrel 连接是最稀缺的宿主资源）。
    /// </summary>
    public int MaxConnectionsPerUser { get; set; } = 10;

    /// <summary>心跳期间是否复验会话有效性（覆盖广播丢失、节点重启错过订阅窗口、令牌自然过期）</summary>
    public bool RevalidateOnHeartbeat { get; set; } = true;

    /// <summary>会话复验周期（秒）。每连接一次 Redis GET，量级 = 在线连接数 / 周期</summary>
    public long RevalidateIntervalSeconds { get; set; } = 300;
}
