using NSubstitute;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Ai.Chat.Turns;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.Ai.Chat;

/// <summary>
/// 智能体与模型解析阶段行为（I-2/I-3/I-4）：解析优先级、受众过滤、治理锁定、
/// 快照参数与临时覆盖合成、指令兜底链与模式协议段。
/// </summary>
public sealed class AiAgentTurnResolverTests
{
    private static AiModelDescriptor Model(string key = "m1", double? temperature = null)
        => new(1, key, $"模型{key}", null, "https://example.com", key, null, 60, 20, null,
            SupportsTools: true, IsDefault: true, Temperature: temperature);

    private static AiPublishedAgent Agent(
        string modelKey = "m1",
        string promptContent = "快照提示",
        AiAgentGovernanceConfig? governance = null,
        AiAgentModelParameters? parameters = null,
        string chatMode = "default")
    {
        var snapshot = new AiAgentSnapshot(
            AiAgentModes.SingleAgent,
            modelKey,
            new AiAgentPromptSnapshot("k", 0, promptContent),
            parameters ?? new AiAgentModelParameters(),
            new AiAgentKnowledgeConfig(),
            new AiAgentSkillsConfig(),
            new AiAgentOrchestrationConfig(),
            new AiAgentBasicConfig(ChatMode: chatMode),
            Governance: governance);
        return new AiPublishedAgent(1, 2, "agent-1", "助手", null, 1, "hash", snapshot, [10]);
    }

    private static AiAgentTurnResolver Create(
        IAiAgentRuntimeReader? reader = null,
        IAiModelRegistry? registry = null,
        IEnumerable<IKnowledgeScopeResolver>? scopeResolvers = null,
        IEnumerable<IAiPromptSlotProvider>? slotProviders = null,
        AiOptions? options = null)
    {
        var monitor = Substitute.For<IOptionsMonitor<AiOptions>>();
        monitor.CurrentValue.Returns(options ?? new AiOptions { Enabled = true });
        return new AiAgentTurnResolver(
            reader ?? Substitute.For<IAiAgentRuntimeReader>(),
            registry ?? Substitute.For<IAiModelRegistry>(),
            Substitute.For<ICurrentClientDomain>(),
            scopeResolvers ?? [],
            slotProviders ?? [],
            monitor);
    }

    private static AiTurnPreparedInput Input(string? modelKey = null, long agentId = 1,
        AiSamplingOverride? overview = null)
        => new("你好", [], string.Empty, false, "session-1", agentId, null, modelKey, overview, null);

    [Fact]
    public async Task 草稿预览取草稿快照()
    {
        var draft = Agent(promptContent: "草稿提示");
        var reader = Substitute.For<IAiAgentRuntimeReader>();
        reader.GetDraftAsync(9, Arg.Any<CancellationToken>()).Returns(draft);
        var registry = Substitute.For<IAiModelRegistry>();
        registry.ResolveAsync("m1", Arg.Any<CancellationToken>()).Returns(Model());
        var resolver = Create(reader: reader, registry: registry);

        var result = await resolver.ResolveAsync(Input() with { PreviewAgentVersionId = 9 }, default);

        Assert.Equal("草稿提示", result.Agent.Config.Prompt.Content);
    }

    [Fact]
    public async Task 指定智能体不可用时显式拒绝()
    {
        var reader = Substitute.For<IAiAgentRuntimeReader>();
        reader.GetAsync(1, Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns((AiPublishedAgent?)null);
        var resolver = Create(reader: reader);

        var error = await Assert.ThrowsAsync<AiChatException>(() =>
            resolver.ResolveAsync(Input(), default));

        Assert.Equal(AiChatErrorCodes.AgentUnavailable, error.ErrorCode);
    }

    [Fact]
    public async Task 未指定智能体且系统助手缺失时回落内置助手()
    {
        var reader = Substitute.For<IAiAgentRuntimeReader>();
        reader.GetByKeyAsync(AiBuiltInAgent.SystemAssistantKey, Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns((AiPublishedAgent?)null);
        var registry = Substitute.For<IAiModelRegistry>();
        registry.ResolveAsync("", Arg.Any<CancellationToken>()).Returns(Model());
        var resolver = Create(reader: reader, registry: registry);

        var result = await resolver.ResolveAsync(Input(agentId: 0), default);

        Assert.Equal(0, result.Agent.AgentId);
    }

    [Fact]
    public async Task 锁定模型的智能体拒绝用户切换模型()
    {
        var reader = Substitute.For<IAiAgentRuntimeReader>();
        reader.GetAsync(1, Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(Agent(governance: new(false)));
        var registry = Substitute.For<IAiModelRegistry>();
        registry.ResolveAsync("other", Arg.Any<CancellationToken>()).Returns(Model("other"));
        var resolver = Create(reader: reader, registry: registry);

        var error = await Assert.ThrowsAsync<AiChatException>(() =>
            resolver.ResolveAsync(Input("other"), default));

        Assert.Equal(AiChatErrorCodes.ModelLocked, error.ErrorCode);
    }

    [Fact]
    public async Task 快照参数覆盖模型默认且生效参数被冻结()
    {
        var reader = Substitute.For<IAiAgentRuntimeReader>();
        reader.GetAsync(1, Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(Agent(parameters: new AiAgentModelParameters(Temperature: 0.2, MaxOutputTokens: 500)));
        var registry = Substitute.For<IAiModelRegistry>();
        registry.ResolveAsync("m1", Arg.Any<CancellationToken>()).Returns(Model(temperature: 0.9));
        var resolver = Create(reader: reader, registry: registry);

        var result = await resolver.ResolveAsync(Input(), default);

        Assert.Equal(0.2, result.Model.Temperature);
        Assert.Equal(500, result.EffectiveParameters.MaxOutputTokens);
    }

    [Fact]
    public async Task 指令兜底链取首个非空且非默认模式追加协议段()
    {
        var slot = Substitute.For<IAiPromptSlotProvider>();
        slot.ResolveAsync(AiPromptSlots.WorkPlan, Arg.Any<CancellationToken>()).Returns("计划协议段");
        var reader = Substitute.For<IAiAgentRuntimeReader>();
        reader.GetAsync(1, Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns(Agent(chatMode: "plan"));
        var registry = Substitute.For<IAiModelRegistry>();
        registry.ResolveAsync("m1", Arg.Any<CancellationToken>()).Returns(Model());
        var resolver = Create(reader: reader, registry: registry, slotProviders: [slot]);

        var result = await resolver.ResolveAsync(Input(), default);

        Assert.Contains("快照提示", result.Instructions);
        Assert.Contains("计划协议段", result.Instructions);
    }
}
