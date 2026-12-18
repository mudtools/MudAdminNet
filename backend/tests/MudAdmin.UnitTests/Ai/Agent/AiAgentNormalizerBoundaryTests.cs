using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System.AiAsset;
using MudAdmin.Application.System.AiAsset.Normalize;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.Ai.Agent;

/// <summary>
/// 归一边界矩阵：采样参数、知识召回、编排预算与引用数量的上下界逐一钉死，
/// 并显式区分草稿入参与快照回填两种引用来源的空语义。
/// </summary>
public sealed class AiAgentNormalizerBoundaryTests
{
    private static readonly AiAgentReferenceInput Draft = new();
    private static readonly AiAgentReferenceInput Snapshot = new(
        SubAgentOrigin: AiAgentReferenceOrigin.SnapshotBackfill,
        SkillOrigin: AiAgentReferenceOrigin.SnapshotBackfill);

    [Theory]
    [InlineData(0, true)]
    [InlineData(2, true)]
    [InlineData(-0.01, false)]
    [InlineData(2.01, false)]
    [InlineData(double.NaN, false)]
    [InlineData(double.PositiveInfinity, false)]
    public void Temperature应按闭区间0到2裁决(double value, bool valid)
        => AssertRange(valid, () => AiAgentConfigNormalizer.NormalizeParameters(
            new AiAgentModelParameters(value, null, null)));

    [Theory]
    [InlineData(0.0001, true)]
    [InlineData(1, true)]
    [InlineData(0, false)]
    [InlineData(-0.5, false)]
    [InlineData(1.01, false)]
    [InlineData(double.PositiveInfinity, false)]
    public void TopP应按开区间0到闭区间1裁决(double value, bool valid)
        => AssertRange(valid, () => AiAgentConfigNormalizer.NormalizeParameters(
            new AiAgentModelParameters(null, value, null)));

    [Theory]
    [InlineData(1, true)]
    [InlineData(1_000_000, true)]
    [InlineData(0, false)]
    [InlineData(1_000_001, false)]
    public void 最大输出长度应按1到1000000裁决(int value, bool valid)
        => AssertRange(valid, () => AiAgentConfigNormalizer.NormalizeParameters(
            new AiAgentModelParameters(null, null, value)));

    [Theory]
    [InlineData(1, true)]
    [InlineData(50, true)]
    [InlineData(0, false)]
    [InlineData(51, false)]
    public void 知识召回TopK应按1到50裁决(int value, bool valid)
        => AssertRange(valid, () => AiAgentKnowledgeNormalizer.Normalize(
            new AiAgentKnowledgeConfig(TopK: value), null));

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(-0.01, false)]
    [InlineData(1.01, false)]
    [InlineData(double.NaN, false)]
    public void 知识相似度阈值应按闭区间0到1裁决(double value, bool valid)
        => AssertRange(valid, () => AiAgentKnowledgeNormalizer.Normalize(
            new AiAgentKnowledgeConfig(Threshold: value), null));

    [Theory]
    [InlineData(1, true)]
    [InlineData(200, true)]
    [InlineData(0, false)]
    [InlineData(201, false)]
    public void 上下文消息条数应按1到200裁决(int value, bool valid)
        => AssertRange(valid, () => AiAgentOrchestrationNormalizer.Normalize(
            new AiAgentOrchestrationConfig(MaxMessages: value), AiAgentModes.SingleAgent,
            AiAgentReferenceOrigin.Draft, null));

    [Theory]
    [InlineData(1_000, true)]
    [InlineData(1_000_000, true)]
    [InlineData(999, false)]
    [InlineData(1_000_001, false)]
    public void 上下文字符预算应按1000到1000000裁决(int value, bool valid)
        => AssertRange(valid, () => AiAgentOrchestrationNormalizer.Normalize(
            new AiAgentOrchestrationConfig(MaxContextChars: value), AiAgentModes.SingleAgent,
            AiAgentReferenceOrigin.Draft, null));

    [Fact]
    public void 引用深度应按1到8裁决且缺省回落8()
    {
        AssertRange(true, () => AiAgentOrchestrationNormalizer.Normalize(
            new AiAgentOrchestrationConfig(MaxReferenceDepth: 1), AiAgentModes.SingleAgent,
            AiAgentReferenceOrigin.Draft, null));
        AssertRange(true, () => AiAgentOrchestrationNormalizer.Normalize(
            new AiAgentOrchestrationConfig(MaxReferenceDepth: 8), AiAgentModes.SingleAgent,
            AiAgentReferenceOrigin.Draft, null));
        AssertRange(false, () => AiAgentOrchestrationNormalizer.Normalize(
            new AiAgentOrchestrationConfig(MaxReferenceDepth: 0), AiAgentModes.SingleAgent,
            AiAgentReferenceOrigin.Draft, null));
        AssertRange(false, () => AiAgentOrchestrationNormalizer.Normalize(
            new AiAgentOrchestrationConfig(MaxReferenceDepth: 9), AiAgentModes.SingleAgent,
            AiAgentReferenceOrigin.Draft, null));

        var normalized = AiAgentOrchestrationNormalizer.Normalize(new AiAgentOrchestrationConfig(),
            AiAgentModes.SingleAgent, AiAgentReferenceOrigin.Draft, null);

        Assert.Equal(8, normalized.MaxReferenceDepth);
    }

    [Fact]
    public void 知识库引用数量应按100为界裁决()
    {
        AssertRange(true, () => AiAgentKnowledgeNormalizer.Normalize(new AiAgentKnowledgeConfig(),
            System.Linq.Enumerable.Repeat(700L, 100).ToArray()));
        AssertRange(false, () => AiAgentKnowledgeNormalizer.Normalize(new AiAgentKnowledgeConfig(),
            System.Linq.Enumerable.Repeat(700L, 101).ToArray()));
    }

    [Fact]
    public void 技能引用数量应按50为界裁决()
    {
        AssertRange(true, () => AiAgentSkillsNormalizer.Normalize(
            new AiAgentSkillsConfig(SkillVersionIds: System.Linq.Enumerable.Repeat(5L, 50).ToArray()),
            AiAgentReferenceOrigin.Draft));
        AssertRange(false, () => AiAgentSkillsNormalizer.Normalize(
            new AiAgentSkillsConfig(SkillVersionIds: System.Linq.Enumerable.Repeat(5L, 51).ToArray()),
            AiAgentReferenceOrigin.Draft));
    }

    [Fact]
    public void MCP服务引用数量应按100为界裁决()
    {
        AssertRange(true, () => AiAgentSkillsNormalizer.Normalize(
            new AiAgentSkillsConfig(McpServerIds: System.Linq.Enumerable.Range(1, 100)
                .Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray()),
            AiAgentReferenceOrigin.Draft));
        AssertRange(false, () => AiAgentSkillsNormalizer.Normalize(
            new AiAgentSkillsConfig(McpServerIds: System.Linq.Enumerable.Range(1, 101)
                .Select(id => id.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray()),
            AiAgentReferenceOrigin.Draft));
    }

    [Fact]
    public void 工具名数量与单项长度应按100乘100裁决()
    {
        string Name(int id) => new string('t', 97) + id.ToString("D3", System.Globalization.CultureInfo.InvariantCulture);
        AssertRange(true, () => AiAgentSkillsNormalizer.Normalize(
            new AiAgentSkillsConfig(ToolNames: System.Linq.Enumerable.Range(1, 100).Select(Name).ToArray()),
            AiAgentReferenceOrigin.Draft));
        AssertRange(false, () => AiAgentSkillsNormalizer.Normalize(
            new AiAgentSkillsConfig(ToolNames: System.Linq.Enumerable.Range(1, 101).Select(Name).ToArray()),
            AiAgentReferenceOrigin.Draft));
        AssertRange(false, () => AiAgentSkillsNormalizer.Normalize(
            new AiAgentSkillsConfig(ToolNames: [new string('t', 101)]),
            AiAgentReferenceOrigin.Draft));
    }

    [Fact]
    public void 草稿入参hierarchical缺少子智能体必须拒绝()
    {
        var config = MinimalConfig() with
        {
            Mode = AiAgentModes.Hierarchical,
            Orchestration = new AiAgentOrchestrationConfig()
        };

        Assert.Throws<ServiceException>(() => AiAgentConfigNormalizer.Normalize(config, Draft));
        Assert.Throws<ServiceException>(() => AiAgentConfigNormalizer.Normalize(
            config with { Orchestration = new AiAgentOrchestrationConfig(SubAgentIds: []) }, Draft));
    }

    [Fact]
    public void 快照回填允许子智能体为空且按关系表归一()
    {
        var config = MinimalConfig() with
        {
            Mode = AiAgentModes.Hierarchical,
            Orchestration = new AiAgentOrchestrationConfig()
        };

        var empty = AiAgentConfigNormalizer.Normalize(config, Snapshot);
        Assert.NotNull(empty.Orchestration!.SubAgentIds);
        Assert.Empty(empty.Orchestration.SubAgentIds!);

        var backfilled = AiAgentConfigNormalizer.Normalize(config,
            new AiAgentReferenceInput(SubAgentIds: [3, 1],
                SubAgentOrigin: AiAgentReferenceOrigin.SnapshotBackfill));
        Assert.Equal([1, 3], backfilled.Orchestration!.SubAgentIds!);
    }

    [Fact]
    public void 草稿与快照的技能空引用语义必须区分()
    {
        var config = MinimalConfig();

        var draft = AiAgentConfigNormalizer.Normalize(
            config with { Skills = new AiAgentSkillsConfig(SkillVersionIds: []) }, Draft);
        Assert.Null(draft.Skills!.SkillVersionIds);

        var snapshot = AiAgentConfigNormalizer.Normalize(config, Snapshot);
        Assert.NotNull(snapshot.Skills!.SkillVersionIds);
        Assert.Empty(snapshot.Skills.SkillVersionIds!);

        var snapshotEmpty = AiAgentConfigNormalizer.Normalize(config,
            new AiAgentReferenceInput(SkillVersionIds: [],
                SkillOrigin: AiAgentReferenceOrigin.SnapshotBackfill));
        Assert.NotNull(snapshotEmpty.Skills!.SkillVersionIds);
        Assert.Empty(snapshotEmpty.Skills.SkillVersionIds!);
    }

    [Fact]
    public void single模式必须清空子智能体声明()
    {
        var config = MinimalConfig() with
        {
            Orchestration = new AiAgentOrchestrationConfig(SubAgentIds: [1, 2])
        };

        var normalized = AiAgentConfigNormalizer.Normalize(config, Draft);

        Assert.Null(normalized.Orchestration!.SubAgentIds);
    }

    private static AiAgentDraftConfig MinimalConfig() => new(
        Mode: AiAgentModes.SingleAgent,
        ModelKey: "chat-main",
        Prompt: new AiAgentPromptReference("system.assistant", 1));

    private static void AssertRange(bool valid, Action action)
    {
        if (valid)
        {
            action();
        }
        else
        {
            Assert.Throws<ServiceException>(action);
        }
    }
}
