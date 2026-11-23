namespace RuoYi.Api.Contracts.Push;

/// <summary>
/// 推送会话端口（对应源 PushSessionManager / SseEmitterSessionManager）：
/// SSE 长连接会话按 (userId, token) 登记在当前节点；Send* 仅达当前节点在线会话，
/// Publish* 经 Redis 主题（global:message）跨节点广播。
/// 实现位于 Api（SseSessionManager，宿主持有 SSE 会话）；消费方（系统用例/工作流/扩展模块）只依赖本端口。
/// </summary>
public interface IPushSessionManager
{
    /// <summary>向指定用户的当前节点会话发送（不落库、不跨节点；等价源 sendMessage(userId, payload)）</summary>
    Task SendMessageAsync(long userId, PushPayload payload, CancellationToken ct = default);

    /// <summary>向当前节点全部在线会话发送（不落库、不跨节点；等价源 sendMessage(payload)）</summary>
    Task SendMessageAsync(PushPayload payload, CancellationToken ct = default);

    /// <summary>发布到全局主题（各节点订阅后分发给本地会话；UserIds 为空即广播；等价源 publishMessage）</summary>
    Task PublishMessageAsync(PushDto dto, CancellationToken ct = default);

    /// <summary>全局广播（等价源 publishAll）</summary>
    Task PublishAllAsync(PushPayload payload, CancellationToken ct = default);

    /// <summary>按 (userId, token) 关闭匹配连接（会话撤销联动；无匹配会话静默成功）</summary>
    Task CloseByTokenAsync(long userId, string token, CancellationToken ct = default);
}

/// <summary>会话撤销广播载荷（主题 session-revoked，逐令牌发布；camelCase JSON）</summary>
public sealed record SessionRevoked(long UserId, string Token);

/// <summary>
/// 跨模块消息服务端口（对应源 ruoyi-api 的 MessageService）：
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