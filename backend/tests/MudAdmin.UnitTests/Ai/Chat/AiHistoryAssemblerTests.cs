using NSubstitute;

using Mediator;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Ai.Chat.Turns;
using MudAdmin.Ai;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Ai.Chat;

/// <summary>
/// 历史装配阶段行为（I-7）：字符预算换算、上下文重置命令、LLM 摘要失败回退规则摘要与压缩审计。
/// </summary>
public sealed class AiHistoryAssemblerTests
{
    private static (AiHistoryAssembler Assembler, IMediator RecorderMediator) Create(
        AiChatSessionContext? context,
        IAiContextSummarizer? summarizer = null,
        bool preview = false)
    {
        var monitor = Substitute.For<IOptionsMonitor<AiOptions>>();
        monitor.CurrentValue.Returns(new AiOptions { Enabled = true });
        var store = Substitute.For<IAiChatSessionStore>();
        store.FindContextAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long?>(),
            Arg.Any<long?>(), Arg.Any<DateTime>(), Arg.Any<TimeSpan>(), Arg.Any<int>(), Arg.Any<int>(),
            Arg.Any<string>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<AiCompactionPolicy?>(),
            Arg.Any<CancellationToken>()).Returns(context);
        var recorderMediator = Substitute.For<IMediator>();
        var recorder = new AiChatTurnRecorder(recorderMediator, Substitute.For<ICurrentUser>(),
            new FakeTimeProvider(), monitor, NullLogger<AiChatTurnRecorder>.Instance);
        var assembler = new AiHistoryAssembler(store,
            summarizer ?? Substitute.For<IAiContextSummarizer>(),
            Substitute.For<IAiTokenCounter>(), recorder, monitor, new FakeTimeProvider(),
            Substitute.For<ICurrentUser>(), NullLogger<AiHistoryAssembler>.Instance);
        return (assembler, recorderMediator);
    }

    private static readonly AiPublishedAgent Agent = new(1, 2, "a", "助手", null, 1, "hash",
        new AiAgentSnapshot(AiAgentModes.SingleAgent, "m1",
            new AiAgentPromptSnapshot("k", 0, null), new AiAgentModelParameters(),
            new AiAgentKnowledgeConfig(), new AiAgentSkillsConfig(),
            new AiAgentOrchestrationConfig(), new AiAgentBasicConfig()), [10]);

        private static readonly AiModelDescriptor Model = new(1, "m1", "模型", null, "https://example.com",
        "m1", null, 60, 20, null, SupportsTools: false, IsDefault: true);

    private static readonly AiChatScope Scope = new(AiChatScopeKinds.Agent, 1, [10],
        new AiAgentKnowledgeConfig());

    private static AiTurnPreparedInput Input(bool preview = false)
        => new("你好", [], null, preview, "session-1", 1, null, null, null, null);

    [Fact]
    public async Task 上下文代际重置时发起点重置命令()
    {
        var (assembler, mediator) = Create(
            new AiChatSessionContext("session-1", "m1", true, []));

        var result = await assembler.AssembleAsync(Agent, Model, Scope, "指令", [], Input(), default);

        Assert.True(result.ContextReset);
        await mediator.Received(1).Send(Arg.Is<ResetAiChatContextCommand>(c =>
            c.SessionId == "session-1" && c.ModelKey == "m1"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 预览模式即使标记重置也不发命令()
    {
        var (assembler, mediator) = Create(
            new AiChatSessionContext("session-1", "m1", true, []));

        var result = await assembler.AssembleAsync(Agent, Model, Scope, "指令", [], Input(preview: true), default);

        Assert.True(result.ContextReset);
        await mediator.DidNotReceive().Send(Arg.Any<ResetAiChatContextCommand>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 摘要缺失且LLM失败时回退规则摘要并写审计()
    {
        var dropped = new[] { new AiChatHistoryMessage("user", "第一个问题") };
        var summarizer = Substitute.For<IAiContextSummarizer>();
        summarizer.SummarizeAsync(Arg.Any<AiModelDescriptor>(), Arg.Any<IReadOnlyList<AiChatHistoryMessage>>(),
            Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns((string?)null);
        var (assembler, _) = Create(new AiChatSessionContext("session-1", "m1", false, [],
            dropped, DroppedThroughSeq: 5), summarizer);

        var result = await assembler.AssembleAsync(Agent, Model, Scope, "指令", [], Input(), default);

        Assert.Contains("第一个问题", result.Summary);
    }
}
