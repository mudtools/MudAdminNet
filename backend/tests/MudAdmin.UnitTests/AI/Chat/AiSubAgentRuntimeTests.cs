using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.AI.Ports;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Middleware;
using MudAdmin.AI.Tools;

using NSubstitute;

namespace MudAdmin.UnitTests.AI.Chat;

/// <summary>
/// 子智能体即工具的运行时护栏：深度上限必须在触达模型前拒绝，
/// 避免递归引用把上下文与配额成倍放大。
/// </summary>
public sealed class AiSubAgentRuntimeTests
{
    [Fact]
    public async Task 引用深度超限应在调用模型前拒绝()
    {
        var client = BuildClient();

        var error = await Assert.ThrowsAsync<AiChatException>(() => client.InvokeAsync(
            BuildSubAgent(77), "输入", "session-1_agent_77",
            new AiSubAgentCallContext(9, 9, "session-1", 8)));

        Assert.Equal(AiChatErrorCodes.AgentDepthExceeded, error.ErrorCode);
        Assert.Contains("深度超过上限", error.Message);
    }

    [Fact]
    public async Task 边界深度仍放行交由后续链路处理()
    {
        var client = BuildClient();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        // depth == maxReferenceDepth 允许；这里依赖后续链路取消，只要不是深度错误即说明已越过护栏
        var error = await Assert.ThrowsAnyAsync<Exception>(() => client.InvokeAsync(
            BuildSubAgent(77), "输入", "session-1_agent_77",
            new AiSubAgentCallContext(9, 8, "session-1", 8), cts.Token));

        Assert.IsNotType<AiChatException>(error);
    }

    private static AiTurnEngine BuildClient()
    {
        var planner = Substitute.For<IAiTurnPlanner>();
        // 越过深度护栏后链路失败：取消类异常由引擎原样透传，用于证明未被深度守卫拦截
        planner.PrepareAsync(Arg.Any<AiChatRequest>(), Arg.Any<AiTurnCallContext>(),
                Arg.Any<IAiSubAgentInvoker?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<(AiTurnPreparation, AiTurnAttemptPlan)>(
                new OperationCanceledException()));
        var fallback = new AiModelFallbackResolver(Substitute.For<IAiModelRegistry>(),
            NullLogger<AiModelFallbackResolver>.Instance);
        var pipeline = new AiMiddlewarePipeline([], []);
        var sequencer = new AiTurnAnswerSequencer(Substitute.For<IAiModelTurnRunner>(), fallback,
            Substitute.For<IAiResponseFinalizer>(), Substitute.For<IAiChatUsageWriter>(),
            Substitute.For<IAiTurnRecorder>(), pipeline, TimeProvider.System,
            NullLogger<AiTurnAnswerSequencer>.Instance);
        var pushCoordinator = new AiTurnPushCoordinator(NullLogger<AiTurnPushCoordinator>.Instance);
        var ledger = Substitute.For<IAiQuotaLedger>();
        var pump = new AiTurnStreamPump(planner, fallback, sequencer, ledger,
            TimeProvider.System, NullLogger<AiTurnStreamPump>.Instance);
        return new(
            planner,
            fallback,
            ledger,
            sequencer,
            pushCoordinator,
            pump,
            Substitute.For<IIdGenerator>(),
            TimeProvider.System,
            NullLogger<AiTurnEngine>.Instance);
    }

    private static AiPublishedAgent BuildSubAgent(long agentId) => new(
        agentId, agentId * 10, $"sub-{agentId}", "数据分析师", "负责取数与报表",
        1, "hash", new AiAgentSnapshot("single", "chat-main",
            new AiAgentPromptSnapshot("system.assistant", 1, "正文"),
            new AiAgentModelParameters(), new AiAgentKnowledgeConfig(),
            new AiAgentSkillsConfig(), new AiAgentOrchestrationConfig(), new AiAgentBasicConfig()),
        []);

}
