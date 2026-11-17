using RuoYi.Api.Contracts.Dtos.Monitor;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.Application.Monitor;

// 读侧说明（方案 B）：Query 定义在应用层，实现位于 Infrastructure/ReadModels/Monitor/OnlineUserQueryHandlers.cs。

/// <summary>
/// 在线用户监控列表（对应源 GET /monitor/online/list）：
/// ipaddr/userName 精确匹配，结果按会话建立顺序倒序（源端 Collections.reverse）。
/// </summary>
public sealed record GetSysOnlineUserPageQuery(string? Ipaddr, string? UserName)
    : IQuery<PageResult<SysUserOnlineVo>>;

/// <summary>当前登录用户的在线设备列表（对应源 GET /monitor/online）</summary>
public sealed record GetSysOnlineSelfQuery : IQuery<PageResult<SysUserOnlineVo>>;
