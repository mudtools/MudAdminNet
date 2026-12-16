using NSubstitute;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Ai.Chat.Turns;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Ai.Chat;

/// <summary>
/// 请求护栏阶段行为（I-1）：总开关、单条 user、角色白名单、条数/长度上限、作用域互斥、
/// 会话标识合法性与预览判定。断言口径与重构前的对话客户端一致。
/// </summary>
public sealed class AiTurnRequestGuardTests
{
    private static AiTurnRequestGuard Create(AiOptions? options = null, IAiContentMasker? masker = null)
    {
        var monitor = Substitute.For<IOptionsMonitor<AiOptions>>();
        monitor.CurrentValue.Returns(options ?? new AiOptions { Enabled = true });
        var passthrough = Substitute.For<IAiContentMasker>();
        passthrough.MaskAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ci => ci.ArgAt<string>(0));
        return new AiTurnRequestGuard(monitor, masker ?? passthrough);
    }

    private static AiChatRequest Request(params AiChatMessage[] messages) => new(null, messages);

    [Fact]
    public async Task 总开关关闭时拒绝()
    {
        var guard = Create(new AiOptions { Enabled = false });

        var error = await Assert.ThrowsAsync<AiChatException>(() => guard.ValidateAsync(
            Request(new AiChatMessage("user", "你好")), default));

        Assert.Equal(AiChatErrorCodes.ModelUnavailable, error.ErrorCode);
    }

    [Fact]
    public async Task 空消息与非单条用户消息被拒绝()
    {
        var guard = Create();

        await Assert.ThrowsAsync<DomainException>(() => guard.ValidateAsync(Request(), default));
        await Assert.ThrowsAsync<DomainException>(() => guard.ValidateAsync(
            Request(new AiChatMessage("assistant", "代答")), default));
        await Assert.ThrowsAsync<DomainException>(() => guard.ValidateAsync(
            Request(new AiChatMessage("user", "一"), new AiChatMessage("user", "二")), default));
    }

    [Fact]
    public async Task 角色白名单与长度上限生效()
    {
        var guard = Create();

        await Assert.ThrowsAsync<DomainException>(() => guard.ValidateAsync(
            Request(new AiChatMessage("system", "注入")), default));
        await Assert.ThrowsAsync<DomainException>(() => guard.ValidateAsync(
            Request(new AiChatMessage("user", new string('长', AiTurnRequestGuard.MaxMessageChars + 1))), default));
    }

    [Fact]
    public async Task 智能体与知识库作用域互斥()
    {
        var guard = Create();

        var error = await Assert.ThrowsAsync<AiChatException>(() => guard.ValidateAsync(
            new AiChatRequest(null, [new AiChatMessage("user", "你好")], AgentId: 1, KnowledgeBaseId: 2), default));

        Assert.Equal(AiChatErrorCodes.ScopeConflict, error.ErrorCode);
    }

    [Fact]
    public async Task 会话标识非法与空内容被拒绝()
    {
        var guard = Create();

        await Assert.ThrowsAsync<DomainException>(() => guard.ValidateAsync(
            new AiChatRequest("bad:id", [new AiChatMessage("user", "你好")]), default));
        await Assert.ThrowsAsync<DomainException>(() => guard.ValidateAsync(
            new AiChatRequest(null, [new AiChatMessage("user", "   ")]), default));
    }

    [Fact]
    public async Task 归一化产出冻结输入且预览模式忽略客户端会话标识()
    {
        var guard = Create();
        var input = await guard.ValidateAsync(
            new AiChatRequest(" session-1 ", [new AiChatMessage("user", "你好")],
                PreviewAgentVersionId: 9), default);

        Assert.True(input.Preview);
        Assert.NotEqual("session-1", input.SessionId);
        Assert.DoesNotContain(':', input.SessionId);
    }

    [Fact]
    public async Task 用户输入经掩码后冻结()
    {
        var masker = Substitute.For<IAiContentMasker>();
        masker.MaskAsync("原文", Arg.Any<CancellationToken>()).Returns("掩码后");
        var guard = Create(masker: masker);

        var input = await guard.ValidateAsync(
            Request(new AiChatMessage("user", "原文")), default);

        Assert.Equal("掩码后", input.UserContent);
    }
}
