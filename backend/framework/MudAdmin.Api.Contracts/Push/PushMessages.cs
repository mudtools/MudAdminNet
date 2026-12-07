using System.Text.Json.Serialization;

using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Api.Contracts.Push;

/// <summary>
/// 推送给前端的统一消息体（对应源 PushPayloadDTO）。
/// Data 为扩展数据（通知场景为 noticeType/noticeTitle/noticeId 等键值对；序列化回填后用 JsonElement 承载）。
/// 扩展数据中的雪花 ID 键必须由生产者以字符串给出（与前端契约一致）。
/// </summary>
public sealed record PushPayload(
    /// <summary>消息记录ID（落库后由消息服务回填；SSE 契约要求字符串，避免 JS 精度丢失）</summary>
    [property: JsonConverter(typeof(LongToStringConverter))]
    long? MessageId,
    /// <summary>消息类型</summary>
    string Type,
    /// <summary>消息来源</summary>
    string Source,
    /// <summary>文本消息</summary>
    string? Message,
    /// <summary>扩展数据</summary>
    object? Data,
    /// <summary>前端跳转路径</summary>
    string? Path,
    /// <summary>时间戳（UTC 毫秒，对应源 System.currentTimeMillis）</summary>
    long Timestamp)
{
    /// <summary>
    /// 构建推送消息体（对应源 PushPayloadDTO.of）；类型/来源缺省时使用系统默认值。
    /// </summary>
    public static PushPayload Of(string type, string source, string? message = null, object? data = null,
        string? path = null)
        => new(null, string.IsNullOrEmpty(type) ? PushType.Message : type,
            string.IsNullOrEmpty(source) ? PushSource.Backend : source,
            message, data, path, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
}

/// <summary>
/// 统一推送 DTO（对应源 PushDTO）：UserIds 为空表示全局广播。
/// 经 Redis 主题（global:message）跨节点传输，序列化为 camelCase JSON。
/// </summary>
public sealed record PushDto(
    /// <summary>目标用户ID列表，为空表示广播</summary>
    IReadOnlyList<long>? UserIds,
    /// <summary>推送消息体</summary>
    PushPayload Payload)
{
    /// <summary>构建指定用户推送消息</summary>
    public static PushDto Of(IReadOnlyList<long> userIds, PushPayload payload) => new(userIds, payload);

    /// <summary>构建广播推送消息</summary>
    public static PushDto Broadcast(PushPayload payload) => new(null, payload);
}