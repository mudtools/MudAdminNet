using NSubstitute;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Application.Auth;

namespace MudAdmin.UnitTests.Identity.Session;

/// <summary>
/// 登出用例测试（docs/需求说明-02-组织机构权限架构.md：幂等 + 吊销会话与 refresh）。
/// 必须经 <see cref="IUserSessionManager.RevokeByTokenAsync"/>：撤销与 session-revoked 广播一次完成，
/// 否则多副本下其他节点的 SSE 连接会在登出后继续接收推送。
/// </summary>
public class LogoutCommandHandlerTests
{
    [Fact]
    public async Task 无令牌应幂等成功()
    {
        var sessionManager = Substitute.For<IUserSessionManager>();
        var handler = new LogoutCommandHandler(sessionManager);

        var result = await handler.Handle(new LogoutCommand(null), CancellationToken.None);

        Assert.True(result);
        await sessionManager.DidNotReceive().RevokeByTokenAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 有令牌应经会话管理撤销并广播()
    {
        var sessionManager = Substitute.For<IUserSessionManager>();
        var handler = new LogoutCommandHandler(sessionManager);

        var result = await handler.Handle(new LogoutCommand("t1"), CancellationToken.None);

        Assert.True(result);
        await sessionManager.Received(1).RevokeByTokenAsync("t1", Arg.Any<CancellationToken>());
    }
}
