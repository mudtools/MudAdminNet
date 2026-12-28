using NSubstitute;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.SharedKernel.Constants;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Middleware;
using MudAdmin.AI.Tools;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Ai.Chat;

/// <summary>
/// 工具集构建阶段行为（I-12）：模型能力门禁、每次尝试独立预算与提案槽位、子智能体归因推导。
/// </summary>
public sealed class AiTurnToolsetBuilderTests
{
    private static (AiTurnToolsetBuilder Builder, ICurrentUser User) Create(bool isAdmin = false, long? userId = 7)
    {
        var monitor = Substitute.For<IOptionsMonitor<AiOptions>>();
        monitor.CurrentValue.Returns(new AiOptions { Enabled = true });
        var user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(userId);
        user.IsAdmin.Returns(isAdmin);
        // 本阶段单测覆盖无工具/工具门禁路径，不触达具体目录实现
        return (new AiTurnToolsetBuilder(null!, Substitute.For<IAiAgentRuntimeReader>(),
            Substitute.For<ICurrentClientDomain>(), user, monitor, new AiAutoRunBudget(),
            Substitute.For<IAiSkillEventRecorder>(), new AiMiddlewarePipeline([], []),
            TimeProvider.System, [], []), user);
    }

    private static AiTurnPreparation Preparation(IReadOnlyList<long>? subAgentIds = null)
        => new("session-1", false, "你好", null, [],
            new AiPublishedAgent(1, 2, "a", "助手", null, 1, "hash",
                new AiAgentSnapshot(AiAgentModes.SingleAgent, "m1",
                    new AiAgentPromptSnapshot("k", 0, string.Empty), new AiAgentModelParameters(),
                    new AiAgentKnowledgeConfig(), new AiAgentSkillsConfig(),
                    new AiAgentOrchestrationConfig(), new AiAgentBasicConfig()), [10],
                SubAgentIds: subAgentIds),
            new AiChatScope(AiChatScopeKinds.Agent, 1, [10], new AiAgentKnowledgeConfig()),
            AiChatModes.Default, [], [], [], null);

    private static AiAgentTurnResolution Resolution()
        => new(Preparation().Agent, Preparation().Scope,
            new AiModelDescriptor(1, "m1", "模型", null, "https://example.com", "m1", null, 60, 20, null,
                SupportsTools: SupportsTools, IsDefault: true),
            null, AiChatModes.Default, new AiAgentModelParameters(), 8,
            AiRetrievalModes.Prefetch, AiAgenticDepths.Medium);

    private const bool SupportsTools = false;

    private static AiTurnCallContext Call() => AiTurnCallContext.Root(new FakeIdGenerator());

    private sealed class FakeIdGenerator : IIdGenerator
    {
        public long NextId() => 1;
    }

    [Fact]
    public async Task 模型不支持工具时不挂载任何工具但仍在作用域内绑定用户与提案槽位()
    {
        var (builder, user) = Create();

        var result = await builder.BuildAsync(Preparation(), Resolution(), Call(), NullLogger<AiTurnPlanner>.Instance, null, default);

        Assert.Empty(result.Tools);
        Assert.Equal(user.UserId, result.Scope.ToolScope.UserId);
        Assert.NotNull(result.Scope.ToolScope.Proposals);
        Assert.NotNull(result.Scope.ToolBudget);
    }

    [Fact]
    public async Task 每次尝试获得全新预算与提案槽位()
    {
        var (builder, _) = Create();

        var first = await builder.BuildAsync(Preparation(), Resolution(), Call(), NullLogger<AiTurnPlanner>.Instance, null, default);
        var second = await builder.BuildAsync(Preparation(), Resolution(), Call(), NullLogger<AiTurnPlanner>.Instance, null, default);

        Assert.NotSame(first.Scope.ToolBudget, second.Scope.ToolBudget);
        Assert.NotSame(first.Scope.ToolScope.Proposals, second.Scope.ToolScope.Proposals);
        Assert.NotSame(first.Scope.ToolScope.DocumentBudget, second.Scope.ToolScope.DocumentBudget);
    }

    [Fact]
    public async Task 子智能体调用方缺位时按无子智能体继续()
    {
        var (builder, _) = Create();

        var result = await builder.BuildAsync(Preparation([3, 4]), Resolution(), Call(),
            NullLogger<AiTurnPlanner>.Instance, null, default);

        Assert.Null(result.Scope.SubContext);
        Assert.Empty(result.Scope.SubAgentNames);
    }

    [Theory]
    [InlineData(40, 40, false)]
    [InlineData(39, 40, false)]
    [InlineData(41, 40, true)]
    [InlineData(1, 0, true)]
    public void 候选数未超过动态检索阈值时不应用工具数预算(int candidates, int threshold, bool expected)
        => Assert.Equal(expected, AiTurnToolsetBuilder.ShouldApplyToolBudget(candidates, threshold));
}
