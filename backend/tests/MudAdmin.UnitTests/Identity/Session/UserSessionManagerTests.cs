using Microsoft.Data.Sqlite;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Domain.System;
using MudAdmin.Composition.Web;
using MudAdmin.Identity;
using MudAdmin.Application.System.Ports;
using MudAdmin.Persistence.FreeSql.Directories;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Identity.Session;

/// <summary>
/// 用户会话管理测试（docs/需求说明-02-组织机构权限架构.md，Sqlite 临时库 + 内存缓存 + 真实 TokenService）：
/// 按用户/角色撤销与刷新、令牌三元组保留、停用用户刷新升级为撤销。
/// </summary>
public sealed class UserSessionManagerTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"mudadmin_usm_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;
    private IFreeSql _raw = null!;
    private MemoryCacheStore _cache = null!;
    private TokenService _tokens = null!;
    private ILoginUserBuilder _builder = null!;
    private IPubSubBus _bus = null!;
    private UserSessionManager _manager = null!;
    private IUserDeviceStore _devices = null!;

    public Task InitializeAsync()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FreeSql:Provider"] = "sqlite",
                ["FreeSql:ConnectionString"] = $"Data Source={_dbPath}",
                ["Encryption:Enabled"] = "false"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddMudAdminInfrastructure(configuration, []);
        _provider = services.BuildServiceProvider();

        _raw = _provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        _raw.CodeFirst.SyncStructure<SysUser>();
        _raw.CodeFirst.SyncStructure<SysUserRole>();

        _cache = new MemoryCacheStore();
        _tokens = new TokenService(Options.Create(new JwtOptions()), _cache);
        _builder = Substitute.For<ILoginUserBuilder>();
        _bus = Substitute.For<IPubSubBus>();
        _devices = Substitute.For<IUserDeviceStore>();
        _manager = new UserSessionManager(_cache, _tokens, new LoginUserStore(_raw), _builder, _bus, _devices,
            NullLogger<UserSessionManager>.Instance);

        _raw.Insert(new List<SysUser>
        {
            new() { UserId = 100, UserName = "tester", NickName = "测试员", Password = "x", Status = "0" },
            new() { UserId = 101, UserName = "tester2", NickName = "测试员2", Password = "x", Status = "0" }
        }).ExecuteAffrows();
        _raw.Insert(new List<SysUserRole>
        {
            new() { UserId = 100, RoleId = 2 },
            new() { UserId = 101, RoleId = 2 }
        }).ExecuteAffrows();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }

        SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException)
        {
            // 临时库文件被占用时忽略
        }
    }

    private async Task<LoginUser> SaveSessionAsync(string token, long userId)
    {
        var user = new LoginUser
        {
            UserId = userId,
            UserType = "sys_user",
            Username = "tester",
            Token = token,
            RefreshToken = "r-" + token,
            ClientId = "c1",
            ClientKey = "c1",
            DeviceType = "pc",
            DeviceId = "app-device",
            ClientVersion = "1.2.3",
            ExpireTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 3_600_000,
            AbsoluteExpireTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 7_200_000,
            LoginTime = 1_700_000_000_000,
            Ipaddr = "10.0.0.1",
            LoginLocation = "测试地点",
            Browser = "test-browser",
            Os = "test-os",
            MenuPermission = new HashSet<string> { "old:perm" }
        };
        await _tokens.SaveSessionAsync(token, user, TimeSpan.FromHours(1));
        return user;
    }

    [Fact]
    public async Task 按用户撤销应吊销全部会话()
    {
        await SaveSessionAsync("t1", 100);
        await SaveSessionAsync("t2", 100);

        await _manager.RevokeByUserAsync(100);

        Assert.Null(await _tokens.LoadSessionAsync("t1"));
        Assert.Null(await _tokens.LoadSessionAsync("t2"));
        Assert.Empty(await _cache.SetMembersAsync(TokenService.UserIndexKey(100)));
        await _devices.Received(1).DeleteByUserAsync(100, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 按用户刷新应保留令牌三元组并更新快照()
    {
        var original = await SaveSessionAsync("t1", 100);
        _builder.BuildAsync(Arg.Any<LoginAccount>(), "c1", null, Arg.Any<CancellationToken>())
            .Returns(new LoginUser { UserId = 100, MenuPermission = new HashSet<string> { "new:perm" } });

        await _manager.RefreshByUserAsync(100);

        var loaded = await _tokens.LoadSessionAsync("t1");
        Assert.NotNull(loaded);
        Assert.Equal("t1", loaded.Token);
        Assert.Equal("r-t1", loaded.RefreshToken);
        Assert.Equal(original.ExpireTime, loaded.ExpireTime);
        Assert.Equal(original.AbsoluteExpireTime, loaded.AbsoluteExpireTime);
        Assert.Equal("c1", loaded.ClientId);
        Assert.Equal("c1", loaded.ClientKey);
        Assert.Equal("pc", loaded.DeviceType);
        Assert.Equal("app-device", loaded.DeviceId);
        Assert.Equal("1.2.3", loaded.ClientVersion);
        Assert.Equal(original.LoginTime, loaded.LoginTime);
        Assert.Equal("10.0.0.1", loaded.Ipaddr);
        Assert.Equal("test-browser", loaded.Browser);
        Assert.Equal("test-os", loaded.Os);
        Assert.Contains("new:perm", loaded.MenuPermission);
        Assert.DoesNotContain("old:perm", loaded.MenuPermission);
    }

    [Fact]
    public async Task 用户停用时刷新应升级为撤销()
    {
        await SaveSessionAsync("t1", 100);
        _raw.Update<SysUser>().Set(a => a.Status, "1").Where(a => a.UserId == 100).ExecuteAffrows();

        await _manager.RefreshByUserAsync(100);

        Assert.Null(await _tokens.LoadSessionAsync("t1"));
        await _builder.DidNotReceive().BuildAsync(Arg.Any<LoginAccount>(), Arg.Any<string?>(), Arg.Any<string?>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 按角色撤销应覆盖关联用户()
    {
        await SaveSessionAsync("t1", 100);
        await SaveSessionAsync("t2", 101);

        await _manager.RevokeByRoleAsync(2);

        Assert.Null(await _tokens.LoadSessionAsync("t1"));
        Assert.Null(await _tokens.LoadSessionAsync("t2"));
    }

    [Fact]
    public async Task 按角色刷新应覆盖关联用户()
    {
        await SaveSessionAsync("t1", 100);
        await SaveSessionAsync("t2", 101);
        _builder.BuildAsync(Arg.Any<LoginAccount>(), "c1", null, Arg.Any<CancellationToken>())
            .Returns(call => new LoginUser
            {
                UserId = call.Arg<LoginAccount>().UserId,
                MenuPermission = new HashSet<string> { "new:perm" }
            });

        await _manager.RefreshByRoleAsync(2);

        var first = await _tokens.LoadSessionAsync("t1");
        var second = await _tokens.LoadSessionAsync("t2");
        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Contains("new:perm", first.MenuPermission);
        Assert.Contains("new:perm", second.MenuPermission);
        Assert.Equal("t1", first.Token);
        Assert.Equal("t2", second.Token);
    }

    [Fact]
    public async Task 按用户撤销应逐令牌广播会话撤销()
    {
        await SaveSessionAsync("t1", 100);
        await SaveSessionAsync("t2", 100);

        await _manager.RevokeByUserAsync(100);

        await _bus.Received(2).PublishAsync(TokenConstants.SessionRevokedTopic,
            Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _bus.Received(1).PublishAsync(TokenConstants.SessionRevokedTopic,
            Arg.Is<string>(p => p.Contains("\"userId\":100") && p.Contains("\"token\":\"t1\"")),
            Arg.Any<CancellationToken>());
        await _bus.Received(1).PublishAsync(TokenConstants.SessionRevokedTopic,
            Arg.Is<string>(p => p.Contains("\"token\":\"t2\"")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 按设备撤销应清理设备推送令牌()
    {
        await SaveSessionAsync("t1", 100);

        await _manager.RevokeByDeviceAsync(100, "app-device", TimeSpan.FromMinutes(1));

        Assert.Null(await _tokens.LoadSessionAsync("t1"));
        await _devices.Received(1).DeleteByDeviceAsync(100, "app-device", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 设备撤销后竞态写入的会话不得再次生效()
    {
        await SaveSessionAsync("t1", 100);
        await _manager.RevokeByDeviceAsync(100, "app-device", TimeSpan.FromHours(1));

        await SaveSessionAsync("t2", 100);

        Assert.Null(await _tokens.LoadSessionAsync("t2"));
        await Assert.ThrowsAsync<NotLoginException>(async () =>
            await _tokens.StoreRefreshTokenAsync("r-t2",
                new RefreshTokenInfo(100, "t2", "c1", "admin", "app-device", "1.2.3"),
                TimeSpan.FromHours(1)));
    }

    [Fact]
    public async Task 重建不存在用户应返回空()
    {
        Assert.Null(await _manager.RebuildAsync(999, "c1"));
    }

    [Fact]
    public async Task 按令牌撤销应吊销会话并广播()
    {
        await SaveSessionAsync("t1", 100);
        await _tokens.StoreRefreshTokenAsync("r-t1", new RefreshTokenInfo(100, "t1", "c1"), TimeSpan.FromHours(1));

        await _manager.RevokeByTokenAsync("t1");

        Assert.Null(await _tokens.LoadSessionAsync("t1"));
        Assert.Null(await _tokens.RedeemRefreshTokenAsync("r-t1"));
        await _bus.Received(1).PublishAsync(TokenConstants.SessionRevokedTopic,
            Arg.Is<string>(p => p.Contains("\"userId\":100") && p.Contains("\"token\":\"t1\"")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 按令牌撤销会话缺失应幂等且经反向键清理刷新记录()
    {
        // 会话已自然过期、仅剩 refresh 记录与反向键
        await _tokens.StoreRefreshTokenAsync("r-t1", new RefreshTokenInfo(100, "t1", "c1"), TimeSpan.FromHours(1));

        await _manager.RevokeByTokenAsync("t1");

        Assert.Null(await _tokens.RedeemRefreshTokenAsync("r-t1"));
        await _bus.DidNotReceive().PublishAsync(TokenConstants.SessionRevokedTopic,
            Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 按用户撤销应清理会话过期后的孤儿refresh()
    {
        // 会话令牌索引已随会话过期（不保存会话），仅剩 refresh 记录与 user 维度索引：
        // 改密/停用走 RevokeByUserAsync，旧设备上的孤儿 refresh 必须一并失效
        await _tokens.StoreRefreshTokenAsync("r1", new RefreshTokenInfo(100, "t1", "c1"), TimeSpan.FromHours(1));
        await _tokens.StoreRefreshTokenAsync("r2", new RefreshTokenInfo(100, "t2", "c1"), TimeSpan.FromHours(1));

        await _manager.RevokeByUserAsync(100);

        Assert.Null(await _tokens.RedeemRefreshTokenAsync("r1"));
        Assert.Null(await _tokens.RedeemRefreshTokenAsync("r2"));
        Assert.Null(await _cache.GetAsync<string>("access_refresh:t1"));
        Assert.Null(await _cache.GetAsync<string>("access_refresh:t2"));
        Assert.Empty(await _cache.SetMembersAsync(TokenService.UserRefreshIndexKey(100)));
    }

    [Fact]
    public async Task 按用户撤销应同时清理活会话与孤儿refresh()
    {
        // 一台在线（会话存活）+ 一台离线（会话已过期仅剩 refresh）：改密后两台设备凭证全部失效
        await SaveSessionAsync("t1", 100);
        await _tokens.StoreRefreshTokenAsync("r-t1", new RefreshTokenInfo(100, "t1", "c1"), TimeSpan.FromHours(1));
        await _tokens.StoreRefreshTokenAsync("r-orphan", new RefreshTokenInfo(100, "t-old", "c1"),
            TimeSpan.FromHours(1));

        await _manager.RevokeByUserAsync(100);

        Assert.Null(await _tokens.LoadSessionAsync("t1"));
        Assert.Null(await _tokens.RedeemRefreshTokenAsync("r-t1"));
        Assert.Null(await _tokens.RedeemRefreshTokenAsync("r-orphan"));
        Assert.Empty(await _cache.SetMembersAsync(TokenService.UserRefreshIndexKey(100)));
    }
}