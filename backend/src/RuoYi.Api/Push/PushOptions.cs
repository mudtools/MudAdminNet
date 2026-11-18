namespace RuoYi.Api.Push;

/// <summary>
/// 推送配置（对应源 MessageProperties，配置节 Message）。
/// </summary>
public sealed class PushOptions
{
    /// <summary>是否启用推送（对应源 message.enabled）</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>SSE 心跳间隔（秒；对应源 message.heartbeat-interval）</summary>
    public long HeartbeatIntervalSeconds { get; set; } = 60;

    /// <summary>全局消息主题（对应源 MessageConstants.MESSAGE_TOPIC = global:message）</summary>
    public string Topic { get; set; } = "global:message";
}