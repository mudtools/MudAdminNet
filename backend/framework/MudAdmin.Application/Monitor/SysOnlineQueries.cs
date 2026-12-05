using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.Monitor;

// 读侧说明（方案 B）：Query 定义在应用层，实现位于 Infrastructure/ReadModels/Monitor/OnlineUserQueryHandlers.cs。

/// <summary>
/// 在线用户监控列表（对应源 GET /monitor/online/list）：
/// ipaddr/userName 精确匹配；同一账号的多次登录聚合为一行（保留最近会话），结果按登录时间倒序。
/// </summary>
public sealed record GetSysOnlineUserPageQuery(string? Ipaddr, string? UserName, string? Keyword)
    : IQuery<PageResult<SysUserOnlineVo>>;

/// <summary>
/// 当前登录用户的在线设备列表（对应源 GET /monitor/online）：
/// 同一设备重复登录会留下多条历史会话，有设备标识时按设备聚合；旧会话无设备标识时按令牌独立展示。
/// </summary>
public sealed record GetSysOnlineSelfQuery : IQuery<PageResult<SysUserOnlineVo>>;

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
    /// <para>
    /// 必须优先比 deviceId：同一设备重复登录会留下多条令牌会话，设备列表按设备聚合后只保留最近一条，
    /// 保留行的 tokenId 往往不是当前令牌，只比 tokenId 会让「当前设备」永远匹配不上，
    /// 也拦不住用户把自己踢下线。
    /// </para>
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
