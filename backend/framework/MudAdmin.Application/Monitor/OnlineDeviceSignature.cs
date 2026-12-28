using MudAdmin.Api.Contracts.Context;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.Monitor;

/// <summary>
/// 在线设备聚合键：有设备标识时按客户端与设备标识聚合；无标识时禁止按环境指纹合并。
/// </summary>
public static class OnlineDeviceSignature
{
    public static string Of(LoginUser session)
        => !string.IsNullOrWhiteSpace(session.DeviceId)
            ? $"device\u001F{session.ClientKey ?? string.Empty}\u001F{session.DeviceId}"
            : $"token\u001F{session.Token ?? string.Empty}";

    /// <summary>
    /// 是否当前请求所在会话（列表 <c>isCurrent</c> 与「撤销自身会话保护」共用的唯一口径）：
    /// <b>同一 userId 且（同一 deviceId，或任一方缺 deviceId 时同一 tokenId）</b>。
    /// 必须优先比 deviceId：同设备重复登录会留多条令牌会话，设备聚合后只保留最近一条，其 tokenId 常非当前令牌——只比 tokenId 会让「当前设备」永不匹配，也拦不住用户把自己踢下线。
    /// </summary>
    /// <param name="token">被判定会话的访问令牌（在线列表取自会话键）</param>
    /// <param name="session">被判定会话快照</param>
    /// <param name="current">当前请求的登录用户；未登录为 null</param>
    public static bool IsCurrent(string? token, LoginUser session, LoginUser? current)
    {
        if (current?.UserId is not { } currentUserId || session.UserId != currentUserId)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(session.DeviceId) && !string.IsNullOrWhiteSpace(current.DeviceId))
        {
            return string.Equals(session.DeviceId, current.DeviceId, StringComparison.Ordinal);
        }

        return !string.IsNullOrWhiteSpace(current.Token)
               && string.Equals(token, current.Token, StringComparison.Ordinal);
    }
}
