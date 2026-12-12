using NSubstitute;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Application.Monitor;
using MudAdmin.Persistence.FreeSql.ReadModels.Monitor;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.Caching;

/// <summary>
/// 缓存运维端点测试（对应源 CacheController 的 getNames/getKeys/getValue/clear*）：
/// 名称→前缀映射、跨缓存读取拦截、越权键清理拦截、会话缓存超管门控与撤销链、目录内清空。
/// </summary>
public class CacheAdminTests
{
    private sealed class FakeCacheAdmin : ICacheAdmin
    {
        public List<string> ScannedPatterns { get; } = [];

        public Dictionary<string, string> Values { get; } = [];

        public List<string> RemovedKeys { get; } = [];

        public List<string> RemovedPatterns { get; } = [];

        public Task<IReadOnlyList<string>> ScanKeysAsync(string pattern, int? maxKeys = null, CancellationToken ct = default)
        {
            ScannedPatterns.Add(pattern);
            var prefix = pattern.TrimEnd('*');
            var keys = Values.Keys.Where(key => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            if (maxKeys is { } limit)
            {
                keys = keys.Take(limit);
            }
            return Task.FromResult<IReadOnlyList<string>>(keys.ToList());
        }

        public Task<long> GetDatabaseSizeAsync(CancellationToken ct = default) => Task.FromResult(0L);

        public Task<IReadOnlyDictionary<string, string>> GetServerInfoAsync(string? section = null,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyDictionary<string, string>>(new Dictionary<string, string>());

        public Task<IReadOnlyList<CacheCommandStat>> GetCommandStatsAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<CacheCommandStat>>([]);

        public Task<string?> GetValueAsync(string key, CancellationToken ct = default)
            => Task.FromResult(Values.GetValueOrDefault(key));

        public Task<bool> RemoveKeyAsync(string key, CancellationToken ct = default)
        {
            RemovedKeys.Add(key);
            return Task.FromResult(true);
        }

        public Task<long> RemoveByPatternAsync(string pattern, CancellationToken ct = default)
        {
            RemovedPatterns.Add(pattern);
            return Task.FromResult(1L);
        }
    }

    private static ICurrentUser User(bool superAdmin)
    {
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.LoginUser.Returns(new LoginUser
        {
            UserId = superAdmin ? SystemConstants.SuperAdminUserId : 2L,
            Username = "u"
        });
        return currentUser;
    }

    private static ICurrentUser Anonymous()
    {
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.LoginUser.Returns((LoginUser?)null);
        return currentUser;
    }

    [Fact]
    public async Task 超管名称清单应覆盖目录内全部缓存()
    {
        var handler = new GetCacheNamesQueryHandler(User(superAdmin: true));
        var names = await handler.Handle(new GetCacheNamesQuery(), default);

        Assert.Equal(9, names.Count);
        Assert.Contains(names, item => item.CacheName == "login_tokens" && !string.IsNullOrWhiteSpace(item.Remark));
        Assert.Contains(names, item => item.CacheName == "sys_dict");
        Assert.Contains(names, item => item.CacheName == "trans");
        Assert.Contains(names, item => item.CacheName == "ai_session");
    }

    [Fact]
    public async Task 非超管名称清单不应含会话缓存()
    {
        var handler = new GetCacheNamesQueryHandler(User(superAdmin: false));
        var names = await handler.Handle(new GetCacheNamesQuery(), default);

        Assert.Equal(8, names.Count);
        Assert.DoesNotContain(names, item => item.CacheName == "login_tokens");
    }

    [Fact]
    public async Task 键列表应使用目录前缀()
    {
        var admin = new FakeCacheAdmin();
        admin.Values["sys_dict:sys_user_sex"] = "x";
        var handler = new GetCacheKeysQueryHandler(admin, User(superAdmin: false));

        var keys = await handler.Handle(new GetCacheKeysQuery("sys_dict"), default);

        Assert.Equal(["sys_dict:*"], admin.ScannedPatterns);
        Assert.Single(keys);
    }

    [Fact]
    public async Task 未知缓存名称应拒绝()
    {
        var handler = new GetCacheKeysQueryHandler(new FakeCacheAdmin(), User(superAdmin: true));
        await Assert.ThrowsAsync<DomainException>(async () =>
            await handler.Handle(new GetCacheKeysQuery("nope"), default));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task 非超管读取会话缓存应拒绝(bool anonymous)
    {
        var admin = new FakeCacheAdmin();
        admin.Values[TokenConstants.LoginTokenPrefix + "abc"] = "{\"RefreshToken\":\"r\"}";
        var currentUser = anonymous ? Anonymous() : User(superAdmin: false);

        await Assert.ThrowsAsync<DomainException>(async () =>
            await new GetCacheKeysQueryHandler(admin, currentUser)
                .Handle(new GetCacheKeysQuery("login_tokens"), default));
        await Assert.ThrowsAsync<DomainException>(async () =>
            await new GetCacheValueQueryHandler(admin, currentUser)
                .Handle(new GetCacheValueQuery("login_tokens", TokenConstants.LoginTokenPrefix + "abc"), default));
        Assert.Empty(admin.ScannedPatterns);
    }

    [Fact]
    public async Task 超管读取会话缓存应放行()
    {
        var admin = new FakeCacheAdmin();
        admin.Values[TokenConstants.LoginTokenPrefix + "abc"] = "session-json";
        var handler = new GetCacheValueQueryHandler(admin, User(superAdmin: true));

        var info = await handler.Handle(
            new GetCacheValueQuery("login_tokens", TokenConstants.LoginTokenPrefix + "abc"), default);

        Assert.Equal("session-json", info.CacheValue);
    }

    [Fact]
    public async Task 跨缓存的键读取应拒绝()
    {
        var admin = new FakeCacheAdmin();
        admin.Values[TokenConstants.LoginTokenPrefix + "abc"] = "secret";
        var handler = new GetCacheValueQueryHandler(admin, User(superAdmin: false));

        var ex = await Assert.ThrowsAsync<DomainException>(async () =>
            await handler.Handle(new GetCacheValueQuery("sys_dict", TokenConstants.LoginTokenPrefix + "abc"), default));
        Assert.Contains("不属于缓存", ex.Message);
    }

    [Fact]
    public async Task 键值详情应返回内容()
    {
        var admin = new FakeCacheAdmin();
        admin.Values["sys_config:sys.account.registerUser"] = "false";
        var handler = new GetCacheValueQueryHandler(admin, User(superAdmin: false));

        var info = await handler.Handle(new GetCacheValueQuery("sys_config", "sys_config:sys.account.registerUser"),
            default);

        Assert.Equal("sys_config", info.CacheName);
        Assert.Equal("false", info.CacheValue);
    }

    [Fact]
    public async Task 键不存在应报错()
    {
        var handler = new GetCacheValueQueryHandler(new FakeCacheAdmin(), User(superAdmin: false));
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new GetCacheValueQuery("sys_dict", "sys_dict:missing"), default));
        Assert.Contains("不存在", ex.Message);
    }

    [Fact]
    public async Task 按名称清理应使用目录前缀()
    {
        var admin = new FakeCacheAdmin();
        await new ClearCacheNameCommandHandler(admin, User(superAdmin: false), Substitute.For<IUserSessionManager>())
            .Handle(new ClearCacheNameCommand("sys_dict"), default);
        Assert.Equal(["sys_dict:*"], admin.RemovedPatterns);
    }

    [Fact]
    public async Task 按名称清理未知缓存应拒绝()
    {
        var admin = new FakeCacheAdmin();
        await Assert.ThrowsAsync<DomainException>(async () =>
            await new ClearCacheNameCommandHandler(admin, User(superAdmin: true), Substitute.For<IUserSessionManager>())
                .Handle(new ClearCacheNameCommand("nope"), default));
        Assert.Empty(admin.RemovedPatterns);
    }

    [Fact]
    public async Task 按非管理键清理应拒绝()
    {
        var admin = new FakeCacheAdmin();
        await Assert.ThrowsAsync<DomainException>(async () =>
            await new ClearCacheKeyCommandHandler(admin, User(superAdmin: true), Substitute.For<IUserSessionManager>())
                .Handle(new ClearCacheKeyCommand("arbitrary:key"), default));
        Assert.Empty(admin.RemovedKeys);
    }

    [Fact]
    public async Task 非超管清理会话缓存应拒绝()
    {
        var admin = new FakeCacheAdmin();
        var sessions = Substitute.For<IUserSessionManager>();
        var currentUser = User(superAdmin: false);

        await Assert.ThrowsAsync<DomainException>(async () =>
            await new ClearCacheNameCommandHandler(admin, currentUser, sessions)
                .Handle(new ClearCacheNameCommand("login_tokens"), default));
        await Assert.ThrowsAsync<DomainException>(async () =>
            await new ClearCacheKeyCommandHandler(admin, currentUser, sessions)
                .Handle(new ClearCacheKeyCommand(TokenConstants.LoginTokenPrefix + "abc"), default));
        await sessions.DidNotReceive().RevokeByTokenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 超管按名称清理会话应走撤销链()
    {
        var admin = new FakeCacheAdmin();
        admin.Values[TokenConstants.LoginTokenPrefix + "t1"] = "s1";
        admin.Values[TokenConstants.LoginTokenPrefix + "t2"] = "s2";
        var sessions = Substitute.For<IUserSessionManager>();

        await new ClearCacheNameCommandHandler(admin, User(superAdmin: true), sessions)
            .Handle(new ClearCacheNameCommand("login_tokens"), default);

        await sessions.Received(1).RevokeByTokenAsync("t1", Arg.Any<CancellationToken>());
        await sessions.Received(1).RevokeByTokenAsync("t2", Arg.Any<CancellationToken>());
        Assert.Empty(admin.RemovedPatterns);
        Assert.Empty(admin.RemovedKeys);
    }

    [Fact]
    public async Task 超管按会话键清理应走撤销链()
    {
        var admin = new FakeCacheAdmin();
        var sessions = Substitute.For<IUserSessionManager>();

        await new ClearCacheKeyCommandHandler(admin, User(superAdmin: true), sessions)
            .Handle(new ClearCacheKeyCommand(TokenConstants.LoginTokenPrefix + "abc"), default);

        await sessions.Received(1).RevokeByTokenAsync("abc", Arg.Any<CancellationToken>());
        Assert.Empty(admin.RemovedKeys);
    }

    [Fact]
    public async Task 清空全部非超管应拒绝()
    {
        var admin = new FakeCacheAdmin();
        await Assert.ThrowsAsync<DomainException>(async () =>
            await new ClearCacheAllCommandHandler(admin, User(superAdmin: false), Substitute.For<IUserSessionManager>())
                .Handle(new ClearCacheAllCommand(), default));
        Assert.Empty(admin.RemovedPatterns);
    }

    [Fact]
    public async Task 清空全部仅清目录内键且会话走撤销链()
    {
        var admin = new FakeCacheAdmin();
        admin.Values[TokenConstants.LoginTokenPrefix + "t1"] = "s1";
        admin.Values["outbox:lock"] = "基础设施键不受影响";
        var sessions = Substitute.For<IUserSessionManager>();

        Assert.True(await new ClearCacheAllCommandHandler(admin, User(superAdmin: true), sessions)
            .Handle(new ClearCacheAllCommand(), default));

        // 目录内 8 类非会话缓存（含 AI 会话）按前缀清理；登录会话走撤销链；不 FLUSHDB、不触目录外键
        Assert.Equal(8, admin.RemovedPatterns.Count);
        Assert.DoesNotContain(TokenConstants.LoginTokenPrefix + "*", admin.RemovedPatterns);
        await sessions.Received(1).RevokeByTokenAsync("t1", Arg.Any<CancellationToken>());
        Assert.Empty(admin.RemovedKeys);
    }
}