using NSubstitute;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Ai.Chat;

/// <summary>
/// 记忆召回阶段行为（I-6）：开关与预览短路、内容掩码、槽位包装与失败降级。
/// </summary>
public sealed class AiMemoryAugmenterTests
{
    private static AiPublishedAgent Agent(bool? memoryEnabled = null)
    {
        var basic = memoryEnabled is null
            ? new AiAgentBasicConfig()
            : new AiAgentBasicConfig(Memory: new AiAgentMemoryConfig(memoryEnabled.Value));
        return new AiPublishedAgent(1, 2, "a", "助手", null, 1, "hash",
            new AiAgentSnapshot(AiAgentModes.SingleAgent, "m1",
                new AiAgentPromptSnapshot("k", 0, string.Empty), new AiAgentModelParameters(),
                new AiAgentKnowledgeConfig(), new AiAgentSkillsConfig(),
                new AiAgentOrchestrationConfig(), basic), [10]);
    }

    private static AiMemoryAugmenter Create(
        IEnumerable<IAiAgentMemoryRetriever>? retrievers = null,
        IEnumerable<IAiPromptSlotProvider>? slots = null,
        AiOptions? options = null,
        long? userId = 7,
        IAiContentMasker? masker = null)
    {
        var monitor = Substitute.For<IOptionsMonitor<AiOptions>>();
        monitor.CurrentValue.Returns(options ?? new AiOptions
        {
            Enabled = true,
            Memory = new AiMemoryOptions { Enabled = true }
        });
        var user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(userId);
        var passthrough = masker ?? Substitute.For<IAiContentMasker>();
        if (masker is null)
        {
            passthrough.MaskAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(ci => ci.ArgAt<string>(0));
        }

        return new AiMemoryAugmenter(retrievers ?? [], passthrough,
            slots ?? [], monitor, user, NullLogger<AiMemoryAugmenter>.Instance);
    }

    private static AiTurnPreparedInput Input(bool preview = false)
        => new("你好", [], string.Empty, preview, "session-1", 1, null, null, null, null);

    [Fact]
    public async Task 预览模式不召回记忆()
    {
        var retriever = Substitute.For<IAiAgentMemoryRetriever>();
        var augmenter = Create(retrievers: [retriever]);

        var result = await augmenter.AugmentAsync(Agent(), Input(preview: true), default);

        Assert.Empty(result);
        await retriever.DidNotReceive().RecallAsync(Arg.Any<AiMemoryRecallRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 部署或智能体开关关闭时不召回()
    {
        var retriever = Substitute.For<IAiAgentMemoryRetriever>();
        var disabled = Create(retrievers: [retriever],
            options: new AiOptions { Enabled = true, Memory = new AiMemoryOptions { Enabled = false } });

        Assert.Empty(await disabled.AugmentAsync(Agent(), Input(), default));

        var agentOff = Create(retrievers: [retriever]);
        Assert.Empty(await agentOff.AugmentAsync(Agent(memoryEnabled: false), Input(), default));
        await retriever.DidNotReceive().RecallAsync(Arg.Any<AiMemoryRecallRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 召回内容掩码后以单条系统消息注入()
    {
        var masker = Substitute.For<IAiContentMasker>();
        masker.MaskAsync("秘密内容", Arg.Any<CancellationToken>()).Returns("已掩码");
        var retriever = Substitute.For<IAiAgentMemoryRetriever>();
        retriever.RecallAsync(Arg.Any<AiMemoryRecallRequest>(), Arg.Any<CancellationToken>())
            .Returns([new AiMemoryRecall(1, "偏好", "秘密内容", 0.9)]);
        var augmenter = Create(retrievers: [retriever], masker: masker);

        var result = await augmenter.AugmentAsync(Agent(), Input(), default);

        var message = Assert.Single(result);
        Assert.Equal("system", message.Role);
        Assert.Contains("- [偏好] 已掩码", message.Content);
    }

    [Fact]
    public async Task 召回异常按无记忆继续()
    {
        var retriever = Substitute.For<IAiAgentMemoryRetriever>();
        retriever.RecallAsync(Arg.Any<AiMemoryRecallRequest>(), Arg.Any<CancellationToken>())
            .Returns<Task<IReadOnlyList<AiMemoryRecall>>>(_ => throw new InvalidOperationException("超时"));
        var augmenter = Create(retrievers: [retriever]);

        var result = await augmenter.AugmentAsync(Agent(), Input(), default);

        Assert.Empty(result);
    }

    [Fact]
    public async Task 召回命中应记录hit指标()
    {
        var retriever = Substitute.For<IAiAgentMemoryRetriever>();
        retriever.RecallAsync(Arg.Any<AiMemoryRecallRequest>(), Arg.Any<CancellationToken>())
            .Returns([new AiMemoryRecall(1, "偏好", "秘密内容", 0.9)]);
        var augmenter = Create(retrievers: [retriever]);
        using var metrics = new AiChatMetricsRecorder();

        await augmenter.AugmentAsync(Agent(), Input(), default);

        var recall = Assert.Single(metrics.Recalls);
        Assert.Equal("hit", recall.Result);
        Assert.True(recall.ElapsedMs >= 0);
    }

    [Fact]
    public async Task 召回为空应记录miss指标()
    {
        var retriever = Substitute.For<IAiAgentMemoryRetriever>();
        retriever.RecallAsync(Arg.Any<AiMemoryRecallRequest>(), Arg.Any<CancellationToken>())
            .Returns([]);
        var augmenter = Create(retrievers: [retriever]);
        using var metrics = new AiChatMetricsRecorder();

        Assert.Empty(await augmenter.AugmentAsync(Agent(), Input(), default));

        Assert.Equal("miss", Assert.Single(metrics.Recalls).Result);
    }

    [Fact]
    public async Task 召回异常应记录failed指标并按无记忆继续()
    {
        var retriever = Substitute.For<IAiAgentMemoryRetriever>();
        retriever.RecallAsync(Arg.Any<AiMemoryRecallRequest>(), Arg.Any<CancellationToken>())
            .Returns<Task<IReadOnlyList<AiMemoryRecall>>>(_ => throw new InvalidOperationException("超时"));
        var augmenter = Create(retrievers: [retriever]);
        using var metrics = new AiChatMetricsRecorder();

        Assert.Empty(await augmenter.AugmentAsync(Agent(), Input(), default));

        Assert.Equal("failed", Assert.Single(metrics.Recalls).Result);
    }

    [Fact]
    public async Task 预览与开关关闭不应产生召回指标()
    {
        var retriever = Substitute.For<IAiAgentMemoryRetriever>();
        var preview = Create(retrievers: [retriever]);
        var disabled = Create(retrievers: [retriever],
            options: new AiOptions { Enabled = true, Memory = new AiMemoryOptions { Enabled = false } });
        using var metrics = new AiChatMetricsRecorder();

        Assert.Empty(await preview.AugmentAsync(Agent(), Input(preview: true), default));
        Assert.Empty(await disabled.AugmentAsync(Agent(), Input(), default));

        Assert.Empty(metrics.Recalls);
    }
}
