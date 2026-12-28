namespace MudAdmin.Api.Contracts.Push;

/// <summary>
/// 跨模块消息服务端口
/// Send* 直发当前节点在线会话（不落库）；Publish* 先落库 sys_message（消息盒子）再经主题广播。
/// 实现位于 Application.System（SysMessageService）；工作流/扩展模块经此端口发送站内消息，
/// 禁止直接写 sys_message 表。
/// </summary>
public interface IMessageService
{
    /// <summary>发送指定用户文本消息（仅当前节点在线会话，不落库）</summary>
    Task SendMessageAsync(long userId, string message, CancellationToken ct = default);

    /// <summary>发送指定用户自定义消息体（仅当前节点在线会话，不落库）</summary>
    Task SendMessageAsync(long userId, PushPayload payload, CancellationToken ct = default);

    /// <summary>全局发送自定义消息体（仅当前节点在线会话，不落库）</summary>
    Task SendMessageAsync(PushPayload payload, CancellationToken ct = default);

    /// <summary>发布指定用户列表消息（落库消息盒子 + 跨节点推送）</summary>
    Task PublishMessageAsync(IReadOnlyList<long> userIds, PushPayload payload, CancellationToken ct = default);

    /// <summary>发布全局广播消息（落库消息盒子 + 跨节点推送）</summary>
    Task PublishAllAsync(PushPayload payload, CancellationToken ct = default);
}
