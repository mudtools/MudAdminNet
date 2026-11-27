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
}
