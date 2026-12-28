using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Identity;

namespace MudAdmin.UnitTests.Identity.Session;

/// <summary>
/// 请求用户解析测试（认证事件链下沉到 Identity 的逻辑）：
/// clientid 声明缺失不触达会话、缓存不可用降级不抛、已验签声明覆盖会话快照。
/// </summary>
public sealed class RequestUserResolverTests
{
    private readonly ITokenService _tokens = Substitute.For<ITokenService>();
    private readonly RequestUserResolver _resolver;

    public RequestUserResolverTests()
    {
        _resolver = new RequestUserResolver(_tokens, NullLogger<RequestUserResolver>.Instance);
    }

    [Fact]
    public async Task clientid声明缺失应失败且不加载会话()
    {
        var result = await _resolver.ResolveAsync(new("raw-token", null));

        Assert.Null(result.User);
        Assert.Equal(RequestUserFailureReason.ClientIdInvalid, result.Failure);
        await _tokens.DidNotReceive().LoadSessionAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 会话不存在应返回SessionMissing()
    {
        _tokens.LoadSessionAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns((LoginUser?)null);

        var result = await _resolver.ResolveAsync(new("raw-token", "client-a"));

        Assert.Null(result.User);
        Assert.Equal(RequestUserFailureReason.SessionMissing, result.Failure);
    }

    [Fact]
    public async Task 缓存不可用应返回SessionUnavailable且不抛异常()
    {
        _tokens.LoadSessionAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task<LoginUser?>>(_ => throw new InvalidOperationException("尚未配置缓存连接（Redis:Configuration）"));

        var result = await _resolver.ResolveAsync(new("raw-token", "client-a"));

        Assert.Null(result.User);
        Assert.Equal(RequestUserFailureReason.SessionUnavailable, result.Failure);
    }

    [Fact]
    public async Task 请求取消异常应向上抛出不被吞掉()
    {
        _tokens.LoadSessionAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task<LoginUser?>>(_ => throw new OperationCanceledException());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _resolver.ResolveAsync(new("raw-token", "client-a")));
    }

    [Fact]
    public async Task 解析成功应已验签clientid覆盖会话快照()
    {
        var snapshot = new LoginUser { UserId = 7, ClientId = "old-client", ClientKey = "old-client" };
        _tokens.LoadSessionAsync("raw-token", Arg.Any<CancellationToken>()).Returns(snapshot);

        var result = await _resolver.ResolveAsync(new("raw-token", "client-b"));

        Assert.Same(snapshot, result.User);
        Assert.Null(result.Failure);
        Assert.Equal("client-b", result.User!.ClientId);
        Assert.Equal("client-b", result.User.ClientKey);
    }
}
