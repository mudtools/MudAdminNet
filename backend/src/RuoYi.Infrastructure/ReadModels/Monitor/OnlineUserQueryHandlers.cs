using RuoYi.Api.Contracts.Auth;
using RuoYi.Api.Contracts.Caching;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Dtos.Monitor;
using RuoYi.Api.Contracts.Models;
using RuoYi.Application.Monitor;
using RuoYi.SharedKernel.Constants;
using RuoYi.SharedKernel.Domain;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Infrastructure.ReadModels.Monitor;

// 读侧（方案 B）：在线会话以 Redis 会话快照为唯一事实源（源端 online_tokens + StpUtil 索引的等价实现）。

/// <summary>
/// 在线用户监控 Handler（对应源 /monitor/online/list）：
/// SCAN 枚举会话键 → 读取会话快照（LoginUser）→ 过滤 → 倒序（源端 Collections.reverse）。
/// 已登出/过期的键由 Redis TTL 自然消失，读取不到时跳过。
/// </summary>
public sealed class GetSysOnlineUserPageQueryHandler(ICacheAdmin cacheAdmin, ITokenService tokenService)
    : IQueryHandler<GetSysOnlineUserPageQuery, PageResult<SysUserOnlineVo>>
{
    public async ValueTask<PageResult<SysUserOnlineVo>> Handle(GetSysOnlineUserPageQuery query, CancellationToken ct)
    {
        var sessions = await OnlineUserReader.LoadAsync(cacheAdmin, tokenService, ct);

        if (!string.IsNullOrEmpty(query.Ipaddr) && !string.IsNullOrEmpty(query.UserName))
        {
            sessions = sessions
                .Where(a => a.Session.Ipaddr == query.Ipaddr && a.Session.Username == query.UserName)
                .ToList();
        }
        else if (!string.IsNullOrEmpty(query.Ipaddr))
        {
            sessions = sessions.Where(a => a.Session.Ipaddr == query.Ipaddr).ToList();
        }
        else if (!string.IsNullOrEmpty(query.UserName))
        {
            sessions = sessions.Where(a => a.Session.Username == query.UserName).ToList();
        }

        sessions.Reverse();
        var rows = sessions.Select(OnlineUserReader.Map).ToList();
        return PageResult<SysUserOnlineVo>.Build(rows);
    }
}

/// <summary>当前用户在线设备 Handler（对应源 /monitor/online 无参端点）</summary>
public sealed class GetSysOnlineSelfQueryHandler(
    ICacheAdmin cacheAdmin,
    ITokenService tokenService,
    ICurrentUser currentUser) : IQueryHandler<GetSysOnlineSelfQuery, PageResult<SysUserOnlineVo>>
{
    public async ValueTask<PageResult<SysUserOnlineVo>> Handle(GetSysOnlineSelfQuery query, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId)
        {
            throw new NotLoginException();
        }

        var sessions = (await OnlineUserReader.LoadAsync(cacheAdmin, tokenService, ct))
            .Where(a => a.Session.UserId == userId)
            .ToList();
        sessions.Reverse();

        var rows = sessions.Select(OnlineUserReader.Map).ToList();
        return PageResult<SysUserOnlineVo>.Build(rows);
    }
}

/// <summary>会话快照读取与投影（在线用户两处复用）</summary>
internal static class OnlineUserReader
{
    public static async Task<List<(string Token, LoginUser Session)>> LoadAsync(ICacheAdmin cacheAdmin,
        ITokenService tokenService, CancellationToken ct)
    {
        var keys = await cacheAdmin.ScanKeysAsync(TokenConstants.LOGIN_TOKEN_PREFIX + "*", ct);
        if (keys.Count == 0)
        {
            return [];
        }

        var tasks = keys.Select(async key =>
        {
            var token = key.StartsWith(TokenConstants.LOGIN_TOKEN_PREFIX, StringComparison.Ordinal)
                ? key[TokenConstants.LOGIN_TOKEN_PREFIX.Length..]
                : key;
            var session = await tokenService.LoadSessionAsync(token, ct);
            return (token, session);
        });

        var results = await Task.WhenAll(tasks);
        return results
            .Where(a => a.session is not null)
            .Select(a => (a.token, a.session!))
            .ToList();
    }

    public static SysUserOnlineVo Map((string Token, LoginUser Session) entry) => new()
    {
        TokenId = entry.Token,
        DeptName = entry.Session.DeptName,
        UserName = entry.Session.Username,
        ClientKey = entry.Session.ClientKey,
        DeviceType = entry.Session.DeviceType,
        Ipaddr = entry.Session.Ipaddr,
        LoginLocation = entry.Session.LoginLocation,
        Browser = entry.Session.Browser,
        Os = entry.Session.Os,
        LoginTime = entry.Session.LoginTime
    };
}
