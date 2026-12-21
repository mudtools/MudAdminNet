using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.SharedKernel.Constants;
using MudAdmin.AI.Usage;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Infrastructure.Abstractions.Text;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

namespace MudAdmin.UnitTests.Ai.Usage;

/// <summary>
/// 上下文用量（docs/需求说明-05-AI.md FR-2）：
/// 会话不存在返回空、未裁剪/已裁剪口径一致、摘要 token 单列、未登录拒绝。
/// </summary>
public sealed class AiContextUsageProviderTests
{
    private const long UserId = 11;

    private static IOptionsMonitor<AiOptions> BuildOptions(string tokenizerModel = "gpt-4")
    {
        var monitor = Substitute.For<IOptionsMonitor<AiOptions>>();
        monitor.CurrentValue.Returns(new AiOptions
        {
            Rag = new AiRagOptions { ChunkTokenizerModel = tokenizerModel }
        });
        return monitor;
    }

    private static ICurrentUser BuildUser(long? userId = UserId)
    {
        var user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(userId);
        return user;
    }

    private static AiChatSessionBrief BuildBrief(string? summary = null) => new(
        "s-1", "gpt-4", null, null, AiChatScopeKinds.Agent, 0, 1, summary, DateTime.UtcNow);

    private static AiContextUsageProvider CreateProvider(IAiChatSessionStore store,
        ICurrentUser? user = null, string tokenizerModel = "gpt-4")
        => new(store,
            Substitute.For<IAiAgentRuntimeReader>(),
            Substitute.For<IAiModelRegistry>(),
            user ?? BuildUser(),
            BuildOptions(tokenizerModel),
            NullLogger<AiContextUsageProvider>.Instance);

    [Fact]
    public async Task 会话不存在应返回空用量()
    {
        var store = Substitute.For<IAiChatSessionStore>();
        store.GetBriefAsync(UserId, "s-1", Arg.Any<CancellationToken>()).Returns((AiChatSessionBrief?)null);

        var usage = await CreateProvider(store).GetAsync("s-1");

        Assert.Null(usage);
    }

    [Fact]
    public async Task 未裁剪时应按保留消息计算用量与轮次()
    {
        var store = Substitute.For<IAiChatSessionStore>();
        store.GetBriefAsync(UserId, "s-1", Arg.Any<CancellationToken>()).Returns(BuildBrief());
        store.GetUsageSnapshotAsync(UserId, "s-1", Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new AiChatUsageSnapshot(
                [new AiChatHistoryMessage("user", "你好"), new AiChatHistoryMessage("assistant", "你好！")],
                [], false, 0));

        var usage = await CreateProvider(store).GetAsync("s-1");

        Assert.NotNull(usage);
        Assert.False(usage.Compacted);
        Assert.Equal(0, usage.SummaryTokens);
        Assert.Equal(1, usage.RetainedTurns);
        Assert.Equal(2, usage.RetainedMessages);
        Assert.Equal(TokenCounter.Count("gpt-4", "你好你好！"), usage.UsedTokens);
        Assert.Equal(Math.Round(5d / 24_000, 4), usage.Percent);
    }

    [Fact]
    public async Task 已裁剪时应单列摘要token并标记压缩()
    {
        var store = Substitute.For<IAiChatSessionStore>();
        store.GetBriefAsync(UserId, "s-1", Arg.Any<CancellationToken>()).Returns(BuildBrief("早前讨论了部署方案"));
        store.GetUsageSnapshotAsync(UserId, "s-1", Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new AiChatUsageSnapshot(
                [new AiChatHistoryMessage("assistant", "继续")], [], true, 4));

        var usage = await CreateProvider(store).GetAsync("s-1");

        Assert.NotNull(usage);
        Assert.True(usage.Compacted);
        Assert.Equal(TokenCounter.Count("gpt-4", "早前讨论了部署方案"), usage.SummaryTokens);
        Assert.Equal(TokenCounter.Count("gpt-4", "继续早前讨论了部署方案"), usage.UsedTokens);
        Assert.Equal(1, usage.RetainedMessages);
    }

    [Fact]
    public async Task 未登录应拒绝读取()
    {
        var store = Substitute.For<IAiChatSessionStore>();

        await Assert.ThrowsAsync<NotLoginException>(
            () => CreateProvider(store, BuildUser(null)).GetAsync("s-1"));
    }
}
