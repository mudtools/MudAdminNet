namespace MudAdmin.Api.Contracts.Push;

/// <summary>原生推送目标；令牌仅用于服务端投递，禁止写入日志或接口响应。</summary>
public sealed record NativePushTarget(long UserId, string DeviceId, string Platform, string PushToken);

/// <summary>原生通知内容；数据值统一为字符串以兼容 FCM 与 APNs。</summary>
public sealed record NativePushMessage(
    string Title,
    string Body,
    IReadOnlyDictionary<string, string> Data);

/// <summary>原生推送发送端口；返回已被供应商确认失效的令牌，由调用方清理登记。</summary>
public interface INativePushSender
{
    Task<IReadOnlyList<NativePushTarget>> SendAsync(NativePushTarget target, NativePushMessage message,
        CancellationToken ct = default);
}