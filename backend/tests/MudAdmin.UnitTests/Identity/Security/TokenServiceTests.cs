using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Identity;
using MudAdmin.SharedKernel.Options;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Identity.Security;

/// <summary>
/// 令牌服务会话生命周期测试（docs/需求说明-02-组织机构权限架构.md）：
/// 用户令牌索引登记/清理、refresh 原子单次兑换、吊销连带清理。
/// </summary>
public class TokenServiceTests
{
    private static TokenService Build(MemoryCacheStore cache)
        => new(Options.Create(new JwtOptions()), cache);

    private static LoginUser User(long userId = 100)
        => new() { UserId = userId, UserType = "sys_user", Username = "tester" };

    [Fact]
    public async Task 保存会话应登记用户令牌索引()
    {
        var cache = new MemoryCacheStore();
        var service = Build(cache);

        await service.SaveSessionAsync("t1", User(), TimeSpan.FromHours(1));
        await service.SaveSessionAsync("t2", User(), TimeSpan.FromHours(1));

        var members = await cache.SetMembersAsync(TokenService.UserIndexKey(100));
        Assert.Equal(2, members.Count);
        Assert.Contains("t1", members);
        Assert.Contains("t2", members);
    }

    [Fact]
    public async Task 兑换刷新令牌应单次生效()
    {
        var cache = new MemoryCacheStore();
        var service = Build(cache);
        var info = new RefreshTokenInfo(100, "a1", "c1");
        await service.StoreRefreshTokenAsync("r1", info, TimeSpan.FromHours(1));

        var first = await service.RedeemRefreshTokenAsync("r1");
        var second = await service.RedeemRefreshTokenAsync("r1");

        Assert.Equal(info, first);
        Assert.Null(second);
    }

    [Fact]
    public async Task 删除会话应同步清理索引()
    {
        var cache = new MemoryCacheStore();
        var service = Build(cache);
        await service.SaveSessionAsync("t1", User(), TimeSpan.FromHours(1));

        await service.RemoveSessionAsync("t1");

        Assert.Null(await service.LoadSessionAsync("t1"));
        Assert.Empty(await cache.SetMembersAsync(TokenService.UserIndexKey(100)));
    }

    [Fact]
    public async Task 吊销应删除会话与刷新记录()
    {
        var cache = new MemoryCacheStore();
        var service = Build(cache);
        var user = User();
        user.RefreshToken = "r1";
        await service.SaveSessionAsync("t1", user, TimeSpan.FromHours(1));
        await service.StoreRefreshTokenAsync("r1", new RefreshTokenInfo(100, "t1", "c1"), TimeSpan.FromHours(1));

        await service.RevokeAsync("t1");

        Assert.Null(await service.LoadSessionAsync("t1"));
        Assert.Null(await service.RedeemRefreshTokenAsync("r1"));
        Assert.Empty(await cache.SetMembersAsync(TokenService.UserIndexKey(100)));
    }

    [Fact]
    public async Task 签发刷新令牌应写反向索引()
    {
        var cache = new MemoryCacheStore();
        var service = Build(cache);

        await service.StoreRefreshTokenAsync("r1", new RefreshTokenInfo(100, "a1", "c1"), TimeSpan.FromHours(1));

        Assert.Equal("r1", await cache.GetAsync<string>("access_refresh:a1"));
    }

    [Fact]
    public async Task 兑换刷新令牌应清理反向索引()
    {
        var cache = new MemoryCacheStore();
        var service = Build(cache);
        await service.StoreRefreshTokenAsync("r1", new RefreshTokenInfo(100, "a1", "c1"), TimeSpan.FromHours(1));

        await service.RedeemRefreshTokenAsync("r1");

        Assert.Null(await cache.GetAsync<string>("access_refresh:a1"));
    }

    [Fact]
    public async Task 会话缺失时吊销应经反向索引清理刷新记录()
    {
        var cache = new MemoryCacheStore();
        var service = Build(cache);
        // 只存 refresh 记录、不存会话：模拟会话已过期但 refresh 仍存活的窗口
        await service.StoreRefreshTokenAsync("r1", new RefreshTokenInfo(100, "a1", "c1"), TimeSpan.FromHours(1));

        await service.RevokeAsync("a1");

        Assert.Null(await service.RedeemRefreshTokenAsync("r1"));
        Assert.Null(await cache.GetAsync<string>("access_refresh:a1"));
    }

    [Fact]
    public async Task 签发刷新令牌应登记用户refresh索引()
    {
        var cache = new MemoryCacheStore();
        var service = Build(cache);

        await service.StoreRefreshTokenAsync("r1", new RefreshTokenInfo(100, "a1", "c1"), TimeSpan.FromHours(1));
        await service.StoreRefreshTokenAsync("r2", new RefreshTokenInfo(100, "a2", "c1"), TimeSpan.FromHours(1));

        var members = await cache.SetMembersAsync(TokenService.UserRefreshIndexKey(100));
        Assert.Equal(2, members.Count);
        Assert.Contains("r1", members);
        Assert.Contains("r2", members);
    }

    [Fact]
    public async Task 兑换刷新令牌应移除用户refresh索引成员()
    {
        var cache = new MemoryCacheStore();
        var service = Build(cache);
        await service.StoreRefreshTokenAsync("r1", new RefreshTokenInfo(100, "a1", "c1"), TimeSpan.FromHours(1));

        await service.RedeemRefreshTokenAsync("r1");

        Assert.Empty(await cache.SetMembersAsync(TokenService.UserRefreshIndexKey(100)));
    }

    [Fact]
    public async Task 吊销刷新令牌应清理记录反向键与索引成员()
    {
        var cache = new MemoryCacheStore();
        var service = Build(cache);
        await service.StoreRefreshTokenAsync("r1", new RefreshTokenInfo(100, "a1", "c1"), TimeSpan.FromHours(1));

        await service.RevokeRefreshTokenAsync("r1");

        Assert.Null(await service.RedeemRefreshTokenAsync("r1"));
        Assert.Null(await cache.GetAsync<string>("access_refresh:a1"));
        Assert.Empty(await cache.SetMembersAsync(TokenService.UserRefreshIndexKey(100)));
    }

    [Fact]
    public async Task 吊销刷新令牌应幂等()
    {
        var cache = new MemoryCacheStore();
        var service = Build(cache);

        await service.RevokeRefreshTokenAsync("not-exist");

        Assert.Empty(await cache.SetMembersAsync(TokenService.UserRefreshIndexKey(100)));
    }

    [Fact]
    public async Task 吊销会话应同步移除用户refresh索引成员()
    {
        var cache = new MemoryCacheStore();
        var service = Build(cache);
        var user = User();
        user.RefreshToken = "r1";
        await service.SaveSessionAsync("t1", user, TimeSpan.FromHours(1));
        await service.StoreRefreshTokenAsync("r1", new RefreshTokenInfo(100, "t1", "c1"), TimeSpan.FromHours(1));

        await service.RevokeAsync("t1");

        Assert.Empty(await cache.SetMembersAsync(TokenService.UserRefreshIndexKey(100)));
    }
}