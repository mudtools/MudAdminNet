using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.SharedKernel.Domain;

namespace MudAdmin.Application.Monitor;

// 读侧说明（方案 B）：Query 定义在应用层，实现位于 Infrastructure/ReadModels/Monitor/OnlineUserQueryHandlers.cs。

/// <summary>
/// 在线用户监控列表
/// ipaddr/userName 精确匹配；同一账号的不同设备会话各自成行，同设备重复登录只保留最近会话，结果按登录时间倒序。
/// </summary>
public sealed record GetSysOnlineUserPageQuery(string? Ipaddr, string? UserName, string? Keyword)
    : IQuery<PageResult<SysUserOnlineVo>>;

/// <summary>
/// 当前登录用户的在线设备列表
/// 同一设备重复登录会留下多条历史会话，有设备标识时按设备聚合；旧会话无设备标识时按令牌独立展示。
/// </summary>
public sealed record GetSysOnlineSelfQuery : IQuery<PageResult<SysUserOnlineVo>>;
