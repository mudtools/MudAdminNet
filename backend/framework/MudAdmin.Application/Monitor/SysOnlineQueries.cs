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
/// 同一设备重复登录会留下多条历史会话，按设备指纹聚合为一行（保留最近会话），结果按登录时间倒序。
/// </summary>
public sealed record GetSysOnlineSelfQuery : IQuery<PageResult<SysUserOnlineVo>>;

/// <summary>
/// 在线设备指纹：客户端 + 设备类型 + 浏览器 + 系统 + IP。
/// 个人中心展示“设备”而非“每次登录”，查询聚合与强制下线都以此为准，保证两边语义一致。
/// </summary>
public static class OnlineDeviceSignature
{
    public static string Of(LoginUser session) => string.Join('\u001F',
        session.ClientKey ?? string.Empty,
        session.DeviceType ?? string.Empty,
        session.Browser ?? string.Empty,
        session.Os ?? string.Empty,
        session.Ipaddr ?? string.Empty);
}
