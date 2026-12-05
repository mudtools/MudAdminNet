using FreeSql;

using NSubstitute;
using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Application.Monitor;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Directories;
using MudAdmin.Persistence.FreeSql.ReadModels.Monitor;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests;

/// <summary>客户端领域规则测试（规则串归一化，对应源 resolveRuleValue/normalizeAccessPath）。</summary>
public class SysClientDomainTests
{
    [Fact]
    public void 规则串应按分隔符拆分并去重()
    {
        var rules = SysClient.SplitRules("password,social;password\r\nsms");

        Assert.Equal(["password", "social", "sms"], rules);
    }

    [Fact]
    public void 访问路径应补齐前导斜杠且通配归一()
    {
        Assert.Equal("/app/**", SysClient.NormalizeAccessPath("app/**"));
        Assert.Equal("/**", SysClient.NormalizeAccessPath("*"));
        Assert.Equal(SysClient.AccessPathAll, SysClient.NormalizeAccessPath("/**"));
        Assert.Null(SysClient.NormalizeAccessPath("  "));
    }

    [Fact]
    public void 新增客户端应归一化规则串()
    {
        var client = SysClient.Create("app", "app-key", "secret", null, ["password", "social"], "pc",
            "app/**", null, "127.0.0.1", null, 1800, 604800, null);

        Assert.Equal("password,social", client.GrantType);
        Assert.Equal("/app/**", client.AccessPath);
        Assert.Equal("127.0.0.1", client.IpWhitelist);
        Assert.Equal(SystemConstants.Normal, client.Status);
        Assert.False(client.IsDisabled);
    }

    [Fact]
    public void 客户端key与秘钥必填()
    {
        Assert.Throws<DomainException>(() => SysClient.Create("app", "  ", "secret", null, ["password"], null,
            null, null, null, null, null, null, null));
        Assert.Throws<DomainException>(() => SysClient.Create("app", "key", null, null, ["password"], null,
            null, null, null, null, null, null, null));
    }
}

/// <summary>客户端用例测试（key 唯一、状态切换）。</summary>
public class SysClientCommandHandlerTests
{
    [Fact]
    public async Task 新增重复客户端key应报错()
    {
        var repository = Substitute.For<ISysClientRepository>();
        repository.ExistsByClientKeyAsync("app", null, Arg.Any<CancellationToken>()).Returns(true);
        var handler = new AddSysClientCommandHandler(repository);

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysClientCommand(new SysClientBo
            {
                ClientKey = "app",
                ClientSecret = "secret",
                GrantTypeList = ["password"]
            }), CancellationToken.None));

        Assert.Equal("新增客户端'app'失败，客户端key已存在", ex.Message);
        await repository.DidNotReceive().AddAsync(Arg.Any<SysClient>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 修改客户端状态应落库()
    {
        var client = SysClient.Create("app", "app-key", "secret", null, ["password"], null, null, null, null, null,
            null, null, null);
        client.Id = 3;
        client.ClearDomainEvents();
        var repository = Substitute.For<ISysClientRepository>();
        repository.GetAsync(3L, Arg.Any<CancellationToken>()).Returns(client);
        repository.UpdateAsync(client, Arg.Any<CancellationToken>()).Returns(true);

        var handler = new ChangeSysClientStatusCommandHandler(repository);
        await handler.Handle(new ChangeSysClientStatusCommand(new SysClientBo
        {
            Id = 3,
            Status = SystemConstants.Disable
        }), CancellationToken.None);

        Assert.True(client.IsDisabled);
        await repository.Received(1).UpdateAsync(client, Arg.Any<CancellationToken>());
        Assert.Equal(["app"], Assert.IsType<SysClientPolicyChangedEvent>(Assert.Single(client.DomainEvents)).ClientIds);
    }

    [Fact]
    public async Task 新增客户端成功后应失效对应策略缓存()
    {
        var repository = Substitute.For<ISysClientRepository>();
        var handler = new AddSysClientCommandHandler(repository);

        await handler.Handle(new AddSysClientCommand(new SysClientBo
        {
            ClientId = "app",
            ClientKey = "app-key",
            ClientSecret = "secret",
            GrantTypeList = ["password"]
        }), CancellationToken.None);

        var created = Assert.IsType<SysClient>(repository.ReceivedCalls()
            .Single(call => call.GetMethodInfo().Name == nameof(ISysClientRepository.AddAsync))
            .GetArguments()[0]);
        Assert.Equal(["app"], Assert.IsType<SysClientPolicyChangedEvent>(Assert.Single(created.DomainEvents)).ClientIds);
    }

    [Fact]
    public async Task 修改客户端id后应同时失效新旧策略缓存()
    {
        var client = SysClient.Create("old-app", "app-key", "secret", null, ["password"], null, null, null, null,
            null, null, null, null);
        client.Id = 3;
        client.ClearDomainEvents();
        var repository = Substitute.For<ISysClientRepository>();
        repository.GetAsync(3L, Arg.Any<CancellationToken>()).Returns(client);
        repository.UpdateAsync(client, Arg.Any<CancellationToken>()).Returns(true);
        var handler = new UpdateSysClientCommandHandler(repository);

        await handler.Handle(new UpdateSysClientCommand(new SysClientBo
        {
            Id = 3,
            ClientId = "new-app"
        }), CancellationToken.None);

        Assert.Equal(["old-app", "new-app"],
            Assert.IsType<SysClientPolicyChangedEvent>(Assert.Single(client.DomainEvents)).ClientIds);
    }

    [Fact]
    public async Task 删除客户端后应失效全部已删除客户端缓存()
    {
        var first = SysClient.Create("app-a", "key-a", "secret", null, ["password"], null, null, null, null,
            null, null, null, null);
        first.Id = 1;
        var second = SysClient.Create("app-b", "key-b", "secret", null, ["password"], null, null, null, null,
            null, null, null, null);
        second.Id = 2;
        var repository = Substitute.For<ISysClientRepository>();
        repository.GetAsync(1L, Arg.Any<CancellationToken>()).Returns(first);
        repository.GetAsync(2L, Arg.Any<CancellationToken>()).Returns(second);
        repository.DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>()).Returns(2);
        var handler = new DeleteSysClientCommandHandler(repository);

        await handler.Handle(new DeleteSysClientCommand([1, 2]), CancellationToken.None);

        await repository.Received(1).DeleteAsync(Arg.Is<IReadOnlyCollection<long>>(ids =>
            ids.Count == 2 && ids.Contains(1L) && ids.Contains(2L)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 策略缓存失效应删除sys_client对应键()
    {
        var cache = Substitute.For<ICacheStore>();
        var distributedLock = Substitute.For<IDistributedLock>();
        distributedLock.LockTakeAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<TimeSpan>(),
            Arg.Any<CancellationToken>()).Returns(true);
        var reader = new ClientPolicyReader(Substitute.For<IFreeSql>(), cache, distributedLock);

        await reader.InvalidateAsync("app");

        await cache.Received(1).RemoveAsync(CacheConstants.SysClientKey + "app", Arg.Any<CancellationToken>());
    }
}

/// <summary>在线用户与缓存监控测试（端口替身，无 Redis 依赖）。</summary>
public class MonitorQueryHandlerTests
{
    private static LoginUser Session(long userId, string userName, string ip, long loginTime = 1) => new()
    {
        UserId = userId,
        Username = userName,
        Ipaddr = ip,
        DeptName = "研发部",
        ClientKey = "pc",
        DeviceType = "pc",
        DeviceId = "device-1",
        LoginTime = loginTime
    };

    private static (ICacheAdmin Admin, ITokenService Tokens) FakeSessions()
    {
        var admin = Substitute.For<ICacheAdmin>();
        admin.ScanKeysAsync(TokenConstants.LoginTokenPrefix + "*", Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns([
                TokenConstants.LoginTokenPrefix + "t1",
                TokenConstants.LoginTokenPrefix + "t2",
                TokenConstants.LoginTokenPrefix + "t3"
            ]);

        var tokens = Substitute.For<ITokenService>();
        tokens.LoadSessionAsync("t1", Arg.Any<CancellationToken>()).Returns(Session(1, "admin", "10.0.0.1", 1));
        tokens.LoadSessionAsync("t2", Arg.Any<CancellationToken>()).Returns(Session(2, "zhangsan", "10.0.0.2", 2));
        tokens.LoadSessionAsync("t3", Arg.Any<CancellationToken>()).Returns((LoginUser?)null);
        return (admin, tokens);
    }

    [Fact]
    public async Task 在线列表应按条件过滤并倒序()
    {
        var (admin, tokens) = FakeSessions();
        var handler = new GetSysOnlineUserPageQueryHandler(admin, tokens, Substitute.For<ICurrentUser>());

        var result = await handler.Handle(new GetSysOnlineUserPageQuery(null, null, null), CancellationToken.None);

        Assert.Equal(2, result.Total);
        Assert.Equal("t2", result.Rows.First().TokenId);
        Assert.Equal("研发部", result.Rows.First().DeptName);
        Assert.Equal("device-1", result.Rows.First().DeviceId);
        // 替身没有登录上下文，任何一行都不该被标成当前设备
        Assert.All(result.Rows, row => Assert.False(row.IsCurrent));
    }

    [Fact]
    public async Task 同一账号多次登录应聚合为最近一次会话()
    {
        var admin = Substitute.For<ICacheAdmin>();
        admin.ScanKeysAsync(TokenConstants.LoginTokenPrefix + "*", Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns([
                TokenConstants.LoginTokenPrefix + "t1",
                TokenConstants.LoginTokenPrefix + "t2",
                TokenConstants.LoginTokenPrefix + "t3"
            ]);

        var tokens = Substitute.For<ITokenService>();
        // t1/t2 为同一账号的两次登录（模拟关闭浏览器未登出留下的历史会话），t3 为另一账号
        tokens.LoadSessionAsync("t1", Arg.Any<CancellationToken>()).Returns(Session(1, "admin", "10.0.0.1", 10));
        tokens.LoadSessionAsync("t2", Arg.Any<CancellationToken>()).Returns(Session(1, "admin", "10.0.0.1", 20));
        tokens.LoadSessionAsync("t3", Arg.Any<CancellationToken>()).Returns(Session(2, "zhangsan", "10.0.0.2", 5));
        var handler = new GetSysOnlineUserPageQueryHandler(admin, tokens, Substitute.For<ICurrentUser>());

        var result = await handler.Handle(new GetSysOnlineUserPageQuery(null, null, null), CancellationToken.None);

        Assert.Equal(2, result.Total);
        Assert.Equal(["t2", "t3"], result.Rows.Select(row => row.TokenId));
    }

    [Fact]
    public async Task 在线列表应按设备标识标记当前会话()
    {
        var (admin, tokens) = FakeSessions();
        var currentUser = Substitute.For<ICurrentUser>();
        // 同一设备重复登录：列表保留的是最近一条令牌（t2），它不是当前令牌，只能靠 deviceId 认本机
        var login = Session(1, "admin", "10.0.0.1", 99);
        login.Token = "t9";
        currentUser.LoginUser.Returns(login);
        var handler = new GetSysOnlineUserPageQueryHandler(admin, tokens, currentUser);

        var result = await handler.Handle(new GetSysOnlineUserPageQuery(null, null, null), CancellationToken.None);

        var mine = Assert.Single(result.Rows, row => row.UserName == "admin");
        Assert.True(mine.IsCurrent);
        Assert.False(Assert.Single(result.Rows, row => row.UserName == "zhangsan").IsCurrent);
    }

    [Fact]
    public async Task 在线列表支持用户名过滤()
    {
        var (admin, tokens) = FakeSessions();
        var handler = new GetSysOnlineUserPageQueryHandler(admin, tokens, Substitute.For<ICurrentUser>());

        var result = await handler.Handle(new GetSysOnlineUserPageQuery("10.0.0.1", "admin", null), CancellationToken.None);

        var row = Assert.Single(result.Rows);
        Assert.Equal("admin", row.UserName);
    }

    [Fact]
    public async Task 当前用户在线设备仅返回本人会话()
    {
        var (admin, tokens) = FakeSessions();
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.UserId.Returns(2L);
        var handler = new GetSysOnlineSelfQueryHandler(admin, tokens, currentUser);

        var result = await handler.Handle(new GetSysOnlineSelfQuery(), CancellationToken.None);

        var row = Assert.Single(result.Rows);
        Assert.Equal("zhangsan", row.UserName);
    }

    [Fact]
    public async Task 当前用户在线设备应按设备聚合为最近会话()
    {
        var admin = Substitute.For<ICacheAdmin>();
        admin.ScanKeysAsync(TokenConstants.LoginTokenPrefix + "*", Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns([
                TokenConstants.LoginTokenPrefix + "t1",
                TokenConstants.LoginTokenPrefix + "t2",
                TokenConstants.LoginTokenPrefix + "t3",
                TokenConstants.LoginTokenPrefix + "t4"
            ]);

        var tokens = Substitute.For<ITokenService>();
        // t1/t2 同一设备重复登录，t3 与 t1 环境相同但设备标识不同，t4 为其他账号
        tokens.LoadSessionAsync("t1", Arg.Any<CancellationToken>()).Returns(Session(1, "admin", "10.0.0.1", 10));
        tokens.LoadSessionAsync("t2", Arg.Any<CancellationToken>()).Returns(Session(1, "admin", "10.0.0.1", 20));
        var otherDevice = Session(1, "admin", "10.0.0.1", 15);
        otherDevice.DeviceId = "device-2";
        tokens.LoadSessionAsync("t3", Arg.Any<CancellationToken>()).Returns(otherDevice);
        tokens.LoadSessionAsync("t4", Arg.Any<CancellationToken>()).Returns(Session(2, "zhangsan", "10.0.0.1", 30));

        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.UserId.Returns(1L);
        var handler = new GetSysOnlineSelfQueryHandler(admin, tokens, currentUser);

        var result = await handler.Handle(new GetSysOnlineSelfQuery(), CancellationToken.None);

        Assert.Equal(2, result.Total);
        Assert.Equal(["t2", "t3"], result.Rows.Select(row => row.TokenId));
    }

    [Fact]
    public async Task 当前用户无设备标识时相同环境会话不得合并()
    {
        var admin = Substitute.For<ICacheAdmin>();
        admin.ScanKeysAsync(TokenConstants.LoginTokenPrefix + "*", Arg.Any<int?>(), Arg.Any<CancellationToken>())
            .Returns([
                TokenConstants.LoginTokenPrefix + "t1",
                TokenConstants.LoginTokenPrefix + "t2"
            ]);
        var tokens = Substitute.For<ITokenService>();
        var first = Session(1, "admin", "10.0.0.1", 10);
        first.DeviceId = null;
        first.Token = "t1";
        var second = Session(1, "admin", "10.0.0.1", 20);
        second.DeviceId = null;
        second.Token = "t2";
        tokens.LoadSessionAsync("t1", Arg.Any<CancellationToken>()).Returns(first);
        tokens.LoadSessionAsync("t2", Arg.Any<CancellationToken>()).Returns(second);
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.UserId.Returns(1L);
        var handler = new GetSysOnlineSelfQueryHandler(admin, tokens, currentUser);

        var result = await handler.Handle(new GetSysOnlineSelfQuery(), CancellationToken.None);

        Assert.Equal(["t2", "t1"], result.Rows.Select(row => row.TokenId));
    }

    [Fact]
    public async Task 强退非本人会话应拒绝()
    {
        var (admin, tokens) = FakeSessions();
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.UserId.Returns(1L);
        var sessions = Substitute.For<IUserSessionManager>();
        var handler = new RemoveSelfOnlineCommandHandler(tokens, sessions, currentUser);

        await Assert.ThrowsAsync<NotLoginException>(async () =>
            await handler.Handle(new RemoveSelfOnlineCommand("t2"), CancellationToken.None));
        await sessions.DidNotReceive().RevokeByTokenAsync("t2", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 强退自身设备当前用户不可知应拒绝()
    {
        var (admin, tokens) = FakeSessions();
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.UserId.Returns((long?)null);
        var sessions = Substitute.For<IUserSessionManager>();
        var handler = new RemoveSelfOnlineCommandHandler(tokens, sessions, currentUser);

        await Assert.ThrowsAsync<NotLoginException>(async () =>
            await handler.Handle(new RemoveSelfOnlineCommand("t1"), CancellationToken.None));
        await sessions.DidNotReceive().RevokeByTokenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 强退自身设备应经设备级会话撤销()
    {
        var (admin, tokens) = FakeSessions();
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.UserId.Returns(1L);
        var sessions = Substitute.For<IUserSessionManager>();
        var handler = new RemoveSelfOnlineCommandHandler(tokens, sessions, currentUser);

        await handler.Handle(new RemoveSelfOnlineCommand("t1"), CancellationToken.None);

        await sessions.Received(1).RevokeByDeviceAsync(1, "device-1",
            Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>());
        await sessions.DidNotReceive().RevokeByTokenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 强退当前设备自身会话应拒绝()
    {
        var (admin, tokens) = FakeSessions();
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.UserId.Returns(1L);
        var login = Session(1, "admin", "10.0.0.1", 99);
        login.Token = "t9";
        currentUser.LoginUser.Returns(login);
        var sessions = Substitute.For<IUserSessionManager>();
        var handler = new RemoveSelfOnlineCommandHandler(tokens, sessions, currentUser);

        // t1 与当前会话同账号同设备：按设备撤销会连本请求一起清掉，必须拒绝
        var error = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new RemoveSelfOnlineCommand("t1"), CancellationToken.None));

        Assert.Equal("不能撤销当前设备", error.Message);
        await sessions.DidNotReceive().RevokeByDeviceAsync(Arg.Any<long>(), Arg.Any<string>(),
            Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 强退其他设备不受当前会话保护影响()
    {
        var tokens = Substitute.For<ITokenService>();
        var other = Session(1, "admin", "10.0.0.1", 20);
        other.DeviceId = "device-2";
        tokens.LoadSessionAsync("t2", Arg.Any<CancellationToken>()).Returns(other);
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.UserId.Returns(1L);
        var login = Session(1, "admin", "10.0.0.1", 99);
        login.Token = "t9";
        currentUser.LoginUser.Returns(login);
        var sessions = Substitute.For<IUserSessionManager>();
        var handler = new RemoveSelfOnlineCommandHandler(tokens, sessions, currentUser);

        await handler.Handle(new RemoveSelfOnlineCommand("t2"), CancellationToken.None);

        await sessions.Received(1).RevokeByDeviceAsync(1, "device-2",
            Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 强退自身设备撤销标记应覆盖刷新令牌有效期()
    {
        var (admin, tokens) = FakeSessions();
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.UserId.Returns(1L);
        var sessions = Substitute.For<IUserSessionManager>();
        var handler = new RemoveSelfOnlineCommandHandler(tokens, sessions, currentUser);

        await handler.Handle(new RemoveSelfOnlineCommand("t1"), CancellationToken.None);

        await sessions.Received(1).RevokeByDeviceAsync(1, "device-1",
            Arg.Is<TimeSpan>(ttl => ttl >= TimeSpan.FromSeconds(TokenConstants.RefreshTokenExpireSeconds)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 强退自身设备应交由设备索引撤销全部历史会话()
    {
        var tokens = Substitute.For<ITokenService>();
        tokens.LoadSessionAsync("t2", Arg.Any<CancellationToken>())
            .Returns(Session(1, "admin", "10.0.0.1", 20));
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.UserId.Returns(1L);
        var sessions = Substitute.For<IUserSessionManager>();
        var handler = new RemoveSelfOnlineCommandHandler(tokens, sessions, currentUser);

        await handler.Handle(new RemoveSelfOnlineCommand("t2"), CancellationToken.None);

        await sessions.Received(1).RevokeByDeviceAsync(1, "device-1",
            Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>());
        await sessions.DidNotReceive().RevokeByTokenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 强退自身设备不得按环境指纹误撤其他设备()
    {
        var tokens = Substitute.For<ITokenService>();
        var target = Session(1, "admin", "10.0.0.1", 20);
        target.DeviceId = "device-2";
        tokens.LoadSessionAsync("t2", Arg.Any<CancellationToken>()).Returns(target);
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.UserId.Returns(1L);
        var sessions = Substitute.For<IUserSessionManager>();
        var handler = new RemoveSelfOnlineCommandHandler(tokens, sessions, currentUser);

        await handler.Handle(new RemoveSelfOnlineCommand("t2"), CancellationToken.None);

        await sessions.Received(1).RevokeByDeviceAsync(1, "device-2",
            Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>());
        await sessions.DidNotReceive().RevokeByTokenAsync("t1", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 强退无设备标识会话应只撤销目标令牌()
    {
        var tokens = Substitute.For<ITokenService>();
        var target = Session(1, "admin", "10.0.0.1", 20);
        target.DeviceId = null;
        tokens.LoadSessionAsync("t2", Arg.Any<CancellationToken>()).Returns(target);
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.UserId.Returns(1L);
        var sessions = Substitute.For<IUserSessionManager>();
        var handler = new RemoveSelfOnlineCommandHandler(tokens, sessions, currentUser);

        await handler.Handle(new RemoveSelfOnlineCommand("t2"), CancellationToken.None);

        await sessions.Received(1).RevokeByTokenAsync("t2", Arg.Any<CancellationToken>());
        await sessions.DidNotReceive().RevokeByDeviceAsync(Arg.Any<long>(), Arg.Any<string>(),
            Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 强退会话不存在应幂等成功()
    {
        var (admin, tokens) = FakeSessions();
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.UserId.Returns(1L);
        var sessions = Substitute.For<IUserSessionManager>();
        var handler = new RemoveSelfOnlineCommandHandler(tokens, sessions, currentUser);

        await handler.Handle(new RemoveSelfOnlineCommand("t3"), CancellationToken.None);

        await sessions.DidNotReceive().RevokeByTokenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 强制下线应按账号撤销全部会话并空令牌幂等()
    {
        var tokens = Substitute.For<ITokenService>();
        tokens.LoadSessionAsync("t1", Arg.Any<CancellationToken>())
            .Returns(Session(1, "admin", "10.0.0.1"));
        var sessions = Substitute.For<IUserSessionManager>();
        var handler = new ForceLogoutCommandHandler(tokens, sessions);

        await handler.Handle(new ForceLogoutCommand("t1"), CancellationToken.None);
        await sessions.Received(1).RevokeByUserAsync(1, Arg.Any<CancellationToken>());
        await sessions.DidNotReceive().RevokeByTokenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());

        await handler.Handle(new ForceLogoutCommand(""), CancellationToken.None);
        await sessions.Received(1).RevokeByUserAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 强制下线会话已失效时按令牌撤销()
    {
        var tokens = Substitute.For<ITokenService>();
        var sessions = Substitute.For<IUserSessionManager>();
        var handler = new ForceLogoutCommandHandler(tokens, sessions);

        await handler.Handle(new ForceLogoutCommand("t1"), CancellationToken.None);

        await sessions.Received(1).RevokeByTokenAsync("t1", Arg.Any<CancellationToken>());
        await sessions.DidNotReceive().RevokeByUserAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 缓存监控应输出INFO库大小与命令统计()
    {
        var admin = Substitute.For<ICacheAdmin>();
        admin.GetServerInfoAsync(null, Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, string> { ["redis_version"] = "8.0.0" });
        admin.GetDatabaseSizeAsync(Arg.Any<CancellationToken>()).Returns(42L);
        admin.GetCommandStatsAsync(Arg.Any<CancellationToken>())
            .Returns([new CacheCommandStat("get", "12")]);

        var handler = new GetCacheMonitorQueryHandler(admin);
        var result = await handler.Handle(new GetCacheMonitorQuery(), CancellationToken.None);

        Assert.Equal(42L, result.DbSize);
        Assert.Equal("8.0.0", result.Info["redis_version"]);
        var stat = Assert.Single(result.CommandStats);
        Assert.Equal("get", stat.Name);
        Assert.Equal("12", stat.Value);
    }
}
