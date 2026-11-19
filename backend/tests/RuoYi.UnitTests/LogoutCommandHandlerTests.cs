using NSubstitute;

using RuoYi.Api.Contracts.Auth;
using RuoYi.Application.Auth;

namespace RuoYi.UnitTests;

/// <summary>登出用例测试（auth-hardening-plan A2：幂等 + 吊销会话与 refresh）。</summary>
public class LogoutCommandHandlerTests
{
    [Fact]
    public async Task 无令牌应幂等成功()
    {
        var tokenService = Substitute.For<ITokenService>();
        var handler = new LogoutCommandHandler(tokenService);

        var result = await handler.Handle(new LogoutCommand(null), CancellationToken.None);

        Assert.True(result);
        await tokenService.DidNotReceive().RevokeAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 有令牌应吊销会话与刷新记录()
    {
        var tokenService = Substitute.For<ITokenService>();
        var handler = new LogoutCommandHandler(tokenService);

        var result = await handler.Handle(new LogoutCommand("t1"), CancellationToken.None);

        Assert.True(result);
        await tokenService.Received(1).RevokeAsync("t1", Arg.Any<CancellationToken>());
    }
}