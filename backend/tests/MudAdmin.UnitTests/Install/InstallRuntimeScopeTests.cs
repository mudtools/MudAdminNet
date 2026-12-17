using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Install;

using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MudAdmin.UnitTests.Install;

/// <summary>
/// 运行态作用域：唯一允许的服务定位点（白名单文件），会话不保存请求级状态、不向步骤暴露提供者。
/// </summary>
public sealed class InstallRuntimeScopeTests
{
    [Fact]
    public void 会话应从运行期容器解析数据库连接()
    {
        using var provider = new ServiceCollection()
            .AddSingleton(Substitute.For<IFreeSql>())
            .BuildServiceProvider();
        using var session = new InstallRuntimeScope(provider.GetRequiredService<IServiceScopeFactory>()).OpenSession();

        Assert.NotNull(session.Database);
    }

    [Fact]
    public async Task 缓存往返成功应返回真()
    {
        var cache = Substitute.For<ICacheStore>();
        cache.GetAsync<string>(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns("ok");
        using var provider = new ServiceCollection().AddSingleton(cache).BuildServiceProvider();
        using var session = new InstallRuntimeScope(provider.GetRequiredService<IServiceScopeFactory>()).OpenSession();

        Assert.True(await session.ProbeCacheRoundTripAsync(CancellationToken.None));
    }

    [Fact]
    public async Task 缓存往返异常应返回假而不是抛出()
    {
        var cache = Substitute.For<ICacheStore>();
        cache.SetAsync(Arg.Any<string>(), Arg.Any<object>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Throws(new InvalidOperationException("redis down"));
        using var provider = new ServiceCollection().AddSingleton(cache).BuildServiceProvider();
        using var session = new InstallRuntimeScope(provider.GetRequiredService<IServiceScopeFactory>()).OpenSession();

        Assert.False(await session.ProbeCacheRoundTripAsync(CancellationToken.None));
    }

    [Fact]
    public void 每次打开会话应创建新的作用域并重新解析依赖()
    {
        var databaseResolved = 0;
        var cacheResolved = 0;
        var cache = Substitute.For<ICacheStore>();
        using var provider = new ServiceCollection()
            .AddScoped<IFreeSql>(_ =>
            {
                databaseResolved++;
                return Substitute.For<IFreeSql>();
            })
            .AddScoped<ICacheStore>(_ =>
            {
                cacheResolved++;
                return cache;
            })
            .BuildServiceProvider();
        var scope = new InstallRuntimeScope(provider.GetRequiredService<IServiceScopeFactory>());

        using (var first = scope.OpenSession())
        {
            Assert.NotNull(first.Database);
        }

        using (var second = scope.OpenSession())
        {
            Assert.NotNull(second.Database);
        }

        // 两次会话各自拿到独立的 Scoped 实例，不会跨会话复用请求级对象
        Assert.Equal(2, databaseResolved);
        Assert.Equal(0, cacheResolved);
    }

    [Fact]
    public void 会话释放后作用域应被回收()
    {
        using var provider = new ServiceCollection()
            .AddSingleton(Substitute.For<IFreeSql>())
            .BuildServiceProvider();
        var scope = new InstallRuntimeScope(provider.GetRequiredService<IServiceScopeFactory>());

        var session = scope.OpenSession();
        Assert.NotNull(session.Database);
        session.Dispose();

        // 作用域已释放，再次解析应失败而不是返回悬挂对象
        Assert.Throws<ObjectDisposedException>(() => _ = session.Database);
    }

    [Fact]
    public void 会话不得向调用方暴露服务提供者()
    {
        var members = typeof(InstallRuntimeSession).GetMembers(System.Reflection.BindingFlags.Public
            | System.Reflection.BindingFlags.Instance);

        Assert.DoesNotContain(members, member => member.Name.Contains("ServiceProvider", StringComparison.Ordinal)
                                                  || member.Name.Contains("Services", StringComparison.Ordinal));
    }
}
