using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System.AiAsset;
using MudAdmin.Application.System.AiAsset.Projection;

namespace MudAdmin.UnitTests.Ai.Agent;

/// <summary>配置→初始编排图投影：字段映射、未映射项提示与列表摘要解析。</summary>
public sealed class AiWorkflowProjectionTests
{
    private static readonly AiAgentPromptSnapshot Prompt = new("system.assistant", 2, "你是知识助手");
    private static readonly string[] ExpectedRetrieveNodeIds = ["begin", "retrieve", "agent", "message"];
    private static readonly string[] ExpectedBasicNodeIds = ["begin", "agent", "message"];
    private static readonly string[] ExpectedRetrieveNodeTypes =
        [AiNodeTypes.Begin, AiNodeTypes.Retrieval, AiNodeTypes.Agent, AiNodeTypes.Message];

    [Fact]
    public void 含知识召回应生成开始_检索_智能体_消息四节点顺序链()
    {
        var config = new AiAgentDraftConfig(
            ModelKey: "chat-main",
            Prompt: new AiAgentPromptReference("system.assistant", 1),
            Parameters: new AiAgentModelParameters(0.3, 0.9, 2048, "medium", "summary"),
            Knowledge: new AiAgentKnowledgeConfig(RecallEnabled: true, TopK: 4, Threshold: 0.5,
                RerankModelKey: "rerank-1", StrictNoHit: true, NoHitReply: "未找到相关资料",
                RetrievalMode: AiRetrievalModes.Agentic),
            Skills: new AiAgentSkillsConfig(ToolNames: ["search", " "], McpServerIds: ["9001", "bad"]));

        var result = AiWorkflowProjector.Project(Prompt, config, [700], [88], [66], promptVersionStale: true);

        Assert.Equal(ExpectedRetrieveNodeIds,
            result.Workflow.Nodes.Select(static node => node.NodeId).ToArray());
        Assert.Equal(ExpectedRetrieveNodeTypes,
            result.Workflow.Nodes.Select(static node => node.Type).ToArray());
        Assert.Equal(3, result.Workflow.Edges.Count);
        Assert.All(result.Workflow.Edges, static edge => Assert.Equal(AiEdgeKinds.Sequential, edge.Kind));

        var retrievalParams = Assert.IsType<JsonElement>(result.Workflow.Nodes[1].Params);
        Assert.Equal(4, retrievalParams.GetProperty("topK").GetInt32());
        Assert.Equal(0.5, retrievalParams.GetProperty("threshold").GetDouble());
        Assert.Equal("rerank-1", retrievalParams.GetProperty("rerankModelKey").GetString());
        Assert.Equal("700",
            retrievalParams.GetProperty("knowledgeIds").EnumerateArray().Single().GetString());

        var agentParams = Assert.IsType<JsonElement>(result.Workflow.Nodes[2].Params);
        Assert.Equal("chat-main", agentParams.GetProperty("modelKey").GetString());
        Assert.Equal(Prompt.Content, agentParams.GetProperty("systemInstruction").GetString());
        Assert.Equal("whitelist", agentParams.GetProperty("toolMode").GetString());
        Assert.Equal("search",
            agentParams.GetProperty("toolNames").EnumerateArray().Single().GetString());
        Assert.Equal("9001",
            agentParams.GetProperty("mcpServerIds").EnumerateArray().Single().GetString());
        Assert.Equal("88",
            agentParams.GetProperty("subAgentIds").EnumerateArray().Single().GetString());
        Assert.Equal(0.3, agentParams.GetProperty("temperature").GetDouble());
        Assert.Equal(2048, agentParams.GetProperty("maxOutputTokens").GetInt32());
        Assert.Equal("medium", agentParams.GetProperty("reasoningEffort").GetString());
        Assert.Equal("summary", agentParams.GetProperty("reasoningOutput").GetString());

        var messageParams = Assert.IsType<JsonElement>(result.Workflow.Nodes[3].Params);
        Assert.Equal("{{agent.content}}", messageParams.GetProperty("template").GetString());
        Assert.True(messageParams.GetProperty("grounding").GetBoolean());

        Assert.Contains(result.Warnings, static item => item.Field == "prompt.version");
        Assert.Contains(result.Warnings, static item => item.Field == "skills.skillVersionIds");
        Assert.Contains(result.Warnings, static item => item.Field == "knowledge.strictNoHit");
        Assert.Contains(result.Warnings, static item => item.Field == "knowledge.noHitReply");
        Assert.Contains(result.Warnings, static item => item.Field == "knowledge.retrievalMode");
        Assert.All(result.Warnings, static item => Assert.False(string.IsNullOrWhiteSpace(item.Suggestion)));
    }

    [Fact]
    public void 关闭知识召回或没有知识引用时不生成检索节点()
    {
        var config = new AiAgentDraftConfig(
            ModelKey: "chat-main",
            Prompt: new AiAgentPromptReference("system.assistant"),
            Knowledge: new AiAgentKnowledgeConfig(RecallEnabled: false, TopK: 6, Threshold: 0.3));

        var result = AiWorkflowProjector.Project(Prompt, config, [700], [], [], promptVersionStale: false);

        Assert.Equal(ExpectedBasicNodeIds,
            result.Workflow.Nodes.Select(static node => node.NodeId).ToArray());
        Assert.Equal(2, result.Workflow.Edges.Count);
        Assert.DoesNotContain(result.Warnings, static item => item.Field.StartsWith("knowledge.", StringComparison.Ordinal));
    }

    [Fact]
    public void 同一配置重复投影结果应语义一致()
    {
        var config = new AiAgentDraftConfig(
            ModelKey: "chat-main",
            Prompt: new AiAgentPromptReference("system.assistant"),
            Knowledge: new AiAgentKnowledgeConfig(RecallEnabled: true, TopK: 5, Threshold: 0.2));

        var first = JsonSerializer.Serialize(AiWorkflowProjector.Project(Prompt, config, [1], [], [], false));
        var second = JsonSerializer.Serialize(AiWorkflowProjector.Project(Prompt, config, [1], [], [], false));

        Assert.Equal(first, second);
    }

    [Fact]
    public void 列表摘要应解析编排态与节点数并兼容缺失与畸形JSON()
    {
        Assert.True(AiAgentConfigCodec.TryGetOrchestrationSummary(
            """{"orchestrationMode":"graph","workflow":{"schemaVersion":1,"nodes":[{"nodeId":"a"},{"nodeId":"b"}],"edges":[]}}""",
            out var mode, out var count));
        Assert.Equal(AiOrchestrationModes.Graph, mode);
        Assert.Equal(2, count);

        Assert.True(AiAgentConfigCodec.TryGetOrchestrationSummary("""{"mode":"single"}""",
            out mode, out count));
        Assert.Equal(AiOrchestrationModes.Config, mode);
        Assert.Equal(0, count);

        Assert.False(AiAgentConfigCodec.TryGetOrchestrationSummary("not-json", out mode, out count));
        Assert.Equal(AiOrchestrationModes.Config, mode);
        Assert.Equal(0, count);

        Assert.False(AiAgentConfigCodec.TryGetOrchestrationSummary("""[]""", out mode, out count));
        Assert.Equal(AiOrchestrationModes.Config, mode);
        Assert.Equal(0, count);
    }
}
