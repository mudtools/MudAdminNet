using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Dtos.Monitor;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Application.Monitor;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Persistence.FreeSql.ReadModels.Monitor;

// 读侧（方案 B）：在线会话以 Redis 会话快照为唯一事实源（源端 online_tokens + StpUtil 索引的等价实现）。

/// <summary>
/// 在线用户监控 Handler（对应源 /monitor/online/list）：
/// SCAN 枚举会话键 → 读取会话快照（LoginUser）→ 过滤 → 按账号聚合（保留最近会话）→ 按登录时间倒序。
/// 已登出/过期的键由 Redis TTL 自然消失，读取不到时跳过。
/// </summary>
public sealed class GetSysOnlineUserPageQueryHandler(
    ICacheAdmin cacheAdmin,
    ITokenService tokenService,
    ICurrentUser currentUser)
    : IQueryHandler<GetSysOnlineUserPageQuery, PageResult<SysUserOnlineVo>>
{
    public async ValueTask<PageResult<SysUserOnlineVo>> Handle(GetSysOnlineUserPageQuery query, CancellationToken cancellationToken)
    {
        var sessions = await OnlineUserReader.LoadAsync(cacheAdmin, tokenService, cancellationToken);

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

        // 关键词：账号/IP/登录地 OR 模糊匹配（会话来自 Redis 快照，过滤在内存完成）
        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var keyword = query.Keyword!;
            sessions = sessions.Where(a =>
                (a.Session.Username?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (a.Session.Ipaddr?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (a.Session.LoginLocation?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();
        }

        // 同一账号因重复登录/多标签/关闭浏览器未登出会在 Redis 中留下多条令牌会话；
        // 在线用户页展示“人”而不是“会话”：每账号只保留最近一次会话（tokenId 取该会话令牌），
        // 否则同一浏览器会贡献几十行重复数据，把真实在线的其他账号挤出首页，在线数也会虚高。
        sessions = sessions
            .Where(a => a.Session.UserId is not null)
            .GroupBy(a => a.Session.UserId)
            .Select(g => g.MaxBy(a => a.Session.LoginTime ?? 0))
            .OrderByDescending(a => a.Session.LoginTime ?? 0)
            .ToList();

        var rows = sessions.Select(entry => OnlineUserReader.Map(entry, currentUser.LoginUser)).ToList();
        return PageResult.Build(rows);
    }
}

/// <summary>当前用户在线设备 Handler（对应源 /monitor/online 无参端点）</summary>
public sealed class GetSysOnlineSelfQueryHandler(
    ICacheAdmin cacheAdmin,
    ITokenService tokenService,
    ICurrentUser currentUser) : IQueryHandler<GetSysOnlineSelfQuery, PageResult<SysUserOnlineVo>>
{
    public async ValueTask<PageResult<SysUserOnlineVo>> Handle(GetSysOnlineSelfQuery query, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            throw new NotLoginException();
        }

        var sessions = (await OnlineUserReader.LoadAsync(cacheAdmin, tokenService, cancellationToken))
            .Where(a => a.Session.UserId == userId)
            // 有设备标识时合并重复登录；无标识时每个令牌独立成行，避免误合并不同设备。
            .GroupBy(a => OnlineDeviceSignature.Of(a.Session))
            .Select(g => g.MaxBy(a => a.Session.LoginTime ?? 0))
            .OrderByDescending(a => a.Session.LoginTime ?? 0)
            .ToList();

        var rows = sessions.Select(entry => OnlineUserReader.Map(entry, currentUser.LoginUser)).ToList();
        return PageResult.Build(rows);
    }
}

/// <summary>会话快照读取与投影（在线用户两处复用）</summary>
internal static class OnlineUserReader
{
    public static async Task<List<(string Token, LoginUser Session)>> LoadAsync(ICacheAdmin cacheAdmin,
        ITokenService tokenService, CancellationToken cancellationToken)
    {
        var keys = await cacheAdmin.ScanKeysAsync(TokenConstants.LoginTokenPrefix + "*", ct: cancellationToken);
        if (keys.Count == 0)
        {
            return [];
        }

        // 有界并发（16）逐键读取会话快照，消除无界 Task.WhenAll 对 Redis 的连接压力。
        // 结果按 keys 原序投影（ConcurrentDictionary 仅做并发安全收集），保证后续 Reverse 语义确定；
        // global:: 前缀：同层存在 ReadModels.System 命名空间，会遮蔽 System.Collections。
        var sessions = new global::System.Collections.Concurrent.ConcurrentDictionary<string, LoginUser>();
        await Parallel.ForEachAsync(keys,
            new ParallelOptions { MaxDegreeOfParallelism = 16, CancellationToken = cancellationToken },
            async (key, token) =>
            {
                var accessToken = key.StartsWith(TokenConstants.LoginTokenPrefix, StringComparison.Ordinal)
                    ? key[TokenConstants.LoginTokenPrefix.Length..]
                    : key;
                var session = await tokenService.LoadSessionAsync(accessToken, token);
                if (session is not null)
                {
                    sessions[accessToken] = session;
                }
            });
        return keys
            .Select(key => key.StartsWith(TokenConstants.LoginTokenPrefix, StringComparison.Ordinal)
                ? key[TokenConstants.LoginTokenPrefix.Length..]
                : key)
            .Where(token => sessions.ContainsKey(token))
            .Select(token => (token, sessions[token]))
            .ToList();
    }

    public static SysUserOnlineVo Map((string Token, LoginUser Session) entry, LoginUser? current) => new()
    {
        TokenId = entry.Token,
        DeviceId = entry.Session.DeviceId,
        IsCurrent = OnlineDeviceSignature.IsCurrent(entry.Token, entry.Session, current),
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
