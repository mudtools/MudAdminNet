using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System;
using MudAdmin.Application.System.AiAsset;
using MudAdmin.Application.System.AiAsset.Normalize;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.Ai.Agent;

public sealed class AiAgentRefNormalizerTests
{
    [Fact]
    public void long引用应过滤非正数去重并按数值升序()
    {
        var ids = AiAgentRefNormalizer.Ids([8, 7, 0, -3, 7]);

        Assert.Equal([7, 8], ids);
    }

    [Fact]
    public void long引用为空时应返回空集合()
    {
        Assert.Empty(AiAgentRefNormalizer.Ids(null));
        Assert.Empty(AiAgentRefNormalizer.Ids([]));
    }

    [Fact]
    public void MCP引用应去空白去重并按数值升序()
    {
        var ids = AiAgentRefNormalizer.McpServerIds(["9002", " 9001 ", "", "9002"]);

        Assert.Equal(["9001", "9002"], ids);
    }

    [Fact]
    public void MCP引用含非法标识时必须拒绝()
    {
        Assert.Throws<ServiceException>(() => AiAgentRefNormalizer.McpServerIds(["abc"]));
        Assert.Throws<ServiceException>(() => AiAgentRefNormalizer.McpServerIds(["0"]));
    }

    [Fact]
    public void 保存侧归一结果应与比较侧回填完全一致()
    {
        var config = new AiAgentDraftConfig(
            Mode: AiAgentModes.Hierarchical,
            ModelKey: "chat-main",
            Prompt: new AiAgentPromptReference("system.assistant", 1),
            Orchestration: new AiAgentOrchestrationConfig(10, 12_000, [3, 1, 3]),
            Knowledge: new AiAgentKnowledgeConfig(),
            Skills: new AiAgentSkillsConfig(["search"], ["9002", " 9001 ", "9002"], [5, 4]));

        var normalized = AiAgentConfigNormalizer.Normalize(config,
            new AiAgentReferenceInput([8, 7], [3, 1, 3], AiAgentReferenceOrigin.SnapshotBackfill,
                [5, 4], AiAgentReferenceOrigin.SnapshotBackfill));

        Assert.Equal([7, 8], normalized.Knowledge!.Ids!);
        Assert.Equal(["9001", "9002"], normalized.Skills!.McpServerIds!);
        Assert.Equal([4, 5], normalized.Skills.SkillVersionIds!);
        Assert.Equal([1, 3], normalized.Orchestration!.SubAgentIds!);

        const string json = """{"modelKey":"chat-main"}""";
        var differences = AiAgentConfigComparer.CompareVersions(json, json,
            new AiAgentVersionRefs([8, 7], ["9002", "9001"], [3, 1], [5, 4]),
            new AiAgentVersionRefs([7, 8], ["9001", "9002"], [1, 3], [4, 5]));

        Assert.Empty(differences);
    }

}
