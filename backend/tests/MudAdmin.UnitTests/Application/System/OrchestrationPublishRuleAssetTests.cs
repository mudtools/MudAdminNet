using System.Text.Json;
using MudAdmin.Application.System;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.System;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Application.System;
using MudAdmin.Domain.AI;
using MudAdmin.Application.System;
using MudAdmin.Domain.System;
using MudAdmin.Application.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.Application.System;

using NSubstitute;
using MudAdmin.Application.System;

namespace MudAdmin.UnitTests.Application.System;

/// <summary>编排发布体检的普通工具、推理/工具能力位与子智能体/MCP/知识库/重排资产校验用例。</summary>
public sealed class OrchestrationPublishRuleAssetTests
{
    private const long SelfAgentId = 1_900_000_000_000_001L;
    private const long SubAgentId = 1_900_000_000_000_099L;

    [Fact]
    public async Task 工具节点普通工具不存在或非普通工具时阻断()
    {
        var tools = Tools(new AiToolDescriptor("search_docs", "检索文档", "d", "MCP",
            AiToolKeys.Mcp("7", "search_docs"), true));
        var rule = CreateRule(tools: tools);
        var workflow = Graph(Node("t", AiNodeTypes.Tool, """{"toolName":"search_docs"}"""));

        var result = await rule.EvaluateAsync(Context(workflow), CancellationToken.None);

        var issue = Assert.Single(result.Issues);
        Assert.Equal("node_tool_unavailable", issue.Code);
        Assert.Equal("params.toolName", issue.Field);
    }

    [Fact]
    public async Task 普通工具授权按ToolKey而非函数名比对()
    {
        var descriptor = new AiToolDescriptor("order.create", "创建订单", "d", "业务",
            "business:order.create", RequiresGrant: true);
        var workflow = Graph(Node("t", AiNodeTypes.Tool, """{"toolName":"order.create"}"""));

        var ungranted = await CreateRule(grantKeys: ["order.create"], tools: Tools(descriptor))
            .EvaluateAsync(Context(workflow), CancellationToken.None);
        var granted = await CreateRule(grantKeys: ["business:order.create"], tools: Tools(descriptor))
            .EvaluateAsync(Context(workflow), CancellationToken.None);

        Assert.Equal("node_tool_not_granted", Assert.Single(ungranted.Issues).Code);
        Assert.Contains("创建订单", Assert.Single(ungranted.Issues).Message);
        Assert.Empty(granted.Issues);
    }

    [Fact]
    public async Task Agent工具白名单在all模式下跳过白名单资产检查且toolNames仍逐项核对()
    {
        var allRule = CreateRule(tools: Tools());
        var allResult = await allRule.EvaluateAsync(Context(Graph(Node("a", AiNodeTypes.Agent,
            """{"modelKey":"chat-main","toolMode":"all","toolNames":["ghost"]}"""))), CancellationToken.None);

        Assert.DoesNotContain(allResult.Issues, issue => issue.Code == "node_tool_unavailable");

        var whitelistResult = await allRule.EvaluateAsync(Context(Graph(Node("a", AiNodeTypes.Agent,
            """{"modelKey":"chat-main","toolMode":"whitelist","toolNames":["ghost"]}"""))), CancellationToken.None);
        var issue = Assert.Single(whitelistResult.Issues);
        Assert.Equal("node_tool_unavailable", issue.Code);
        Assert.Equal("params.toolNames", issue.Field);
    }

    [Fact]
    public async Task 推理需求none不触发而summary触发且field指向实际来源参数()
    {
        var noReasoningModel = ChatModel() with { SupportsReasoning = false };
        var rule = CreateRule(models: [noReasoningModel]);

        var noneResult = await rule.EvaluateAsync(Context(Graph(Node("l", AiNodeTypes.Llm,
            """{"modelKey":"chat-main","reasoningEffort":"none","reasoningOutput":"none"}"""))), CancellationToken.None);
        Assert.Empty(noneResult.Issues);

        var summaryResult = await rule.EvaluateAsync(Context(Graph(Node("l", AiNodeTypes.Llm,
            """{"modelKey":"chat-main","reasoningOutput":"summary"}"""))), CancellationToken.None);
        var issue = Assert.Single(summaryResult.Issues);
        Assert.Equal("node_model_capability_missing", issue.Code);
        Assert.Equal("params.reasoningOutput", issue.Field);

        var agentResult = await rule.EvaluateAsync(Context(Graph(Node("a", AiNodeTypes.Agent,
            """{"modelKey":"chat-main","reasoningEffort":"high"}"""))), CancellationToken.None);
        var agentIssue = Assert.Single(agentResult.Issues);
        Assert.Equal("node_model_capability_missing", agentIssue.Code);
        Assert.Equal("params.reasoningEffort", agentIssue.Field);
    }

    [Fact]
    public async Task allowWriteTools单独开启不算使用工具能力而MCP与子智能体声明算()
    {
        var noToolsModel = ChatModel() with { SupportsTools = false };
        var rule = CreateRule(models: [noToolsModel]);

        var onlySwitch = await rule.EvaluateAsync(Context(Graph(Node("a", AiNodeTypes.Agent,
            """{"modelKey":"chat-main","allowWriteTools":true}"""))), CancellationToken.None);
        Assert.Empty(onlySwitch.Issues);

        var byMode = await rule.EvaluateAsync(Context(Graph(Node("a", AiNodeTypes.Agent,
            """{"modelKey":"chat-main","toolMode":"all"}"""))), CancellationToken.None);
        Assert.Equal("params.toolMode", Assert.Single(byMode.Issues).Field);

        var byMcp = await rule.EvaluateAsync(Context(Graph(Node("a", AiNodeTypes.Agent,
            """{"modelKey":"chat-main","mcpServerIds":["55"]}"""))), CancellationToken.None);
        Assert.Equal("params.mcpServerIds", Assert.Single(byMcp.Issues).Field);

        var bySub = await rule.EvaluateAsync(Context(Graph(Node("a", AiNodeTypes.Agent,
            """{"modelKey":"chat-main","subAgentIds":["56"]}"""))), CancellationToken.None);
        Assert.Equal("params.subAgentIds", Assert.Single(bySub.Issues).Field);
    }

    [Fact]
    public async Task 子智能体自引用与graph或未发布目标阻断且正常已发布目标通过()
    {
        var normalSub = PublishedAgent(SubAgentId, AiOrchestrationModes.Config);
        var graphSub = PublishedAgent(SubAgentId + 1, AiOrchestrationModes.Graph);
        var runtime = Substitute.For<IAiAgentRuntimeReader>();
        runtime.ListPublishedByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<AiPublishedAgent>>(
                ((IReadOnlyCollection<long>)call[0]!).Where(id => id == normalSub.AgentId || id == graphSub.AgentId)
                    .Select(id => id == normalSub.AgentId ? normalSub : graphSub).ToArray()));

        var rule = CreateRule(agentReaders: [runtime]);
        var result = await rule.EvaluateAsync(Context(Graph(Node("a", AiNodeTypes.Agent,
            $$"""{"modelKey":"chat-main","subAgentIds":["{{SelfAgentId}}","{{SubAgentId + 1}}","777","{{SubAgentId}}"]}"""))),
            CancellationToken.None);

        Assert.Equal(3, result.Issues.Count);
        Assert.Contains(result.Issues, issue => issue.Code == "node_subagent_self_reference"
            && issue.Field == "params.subAgentIds");
        Assert.Equal(2, result.Issues.Count(issue => issue.Code == "node_subagent_unavailable"));
    }

    [Fact]
    public async Task MCP未启用与知识库不健康或零占位均阻断()
    {
        var mcpDirectory = Substitute.For<IAiMcpServerDirectory>();
        mcpDirectory.ListEnabledAsync(Arg.Any<CancellationToken>()).Returns(
            new[] { new AiMcpServerConnection(10, "mcp-a", "https://example.com", new Dictionary<string, string>(), 1) });
        var knowledge = Substitute.For<IAiKnowledgeCatalog>();
        knowledge.GetHealthAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<AiKnowledgeHealth>>(
                ((IReadOnlyCollection<long>)call[0]!).Where(id => id == 20)
                    .Select(id => new AiKnowledgeHealth(id, "kb", true, false, true, 1024, 1, 1, 0, 0)).ToArray()));

        var rule = CreateRule(mcpDirectories: [mcpDirectory], knowledgeCatalogs: [knowledge]);
        var result = await rule.EvaluateAsync(Context(
            Graph(
                Node("a", AiNodeTypes.Agent, """{"modelKey":"chat-main","mcpServerIds":["10","11"]}"""),
                Node("r", AiNodeTypes.Retrieval, """{"knowledgeIds":["20","21","0"]}"""))),
            CancellationToken.None);

        var mcpIssue = Assert.Single(result.Issues, issue => issue.Code == "node_mcp_unavailable");
        Assert.Equal("params.mcpServerIds", mcpIssue.Field);
        Assert.Equal(3, result.Issues.Count(issue => issue.Code == "node_knowledge_unavailable"
            && issue.Field == "params.knowledgeIds"));
    }

    [Fact]
    public async Task 重排模型存在性启用态与类型逐项校验()
    {
        var models = new[]
        {
            ChatModel(),
            new AiModelCatalogItem(1, "rerank-off", "停用重排", AiModelTypes.Rerank, false, false, 30, null),
            new AiModelCatalogItem(2, "rerank-ok", "重排", AiModelTypes.Rerank, false, true, 30, null)
        };
        var rule = CreateRule(models: models);

        var missing = await rule.EvaluateAsync(Context(Graph(Node("r", AiNodeTypes.Retrieval,
            """{"knowledgeIds":["20"],"rerankModelKey":"ghost-rerank"}"""))), CancellationToken.None);
        Assert.Equal("node_rerank_model_unavailable", Assert.Single(missing.Issues).Code);

        var disabled = await rule.EvaluateAsync(Context(Graph(Node("r", AiNodeTypes.Retrieval,
            """{"knowledgeIds":["20"],"rerankModelKey":"rerank-off"}"""))), CancellationToken.None);
        Assert.Equal("node_rerank_model_unavailable", Assert.Single(disabled.Issues).Code);

        var wrongType = await rule.EvaluateAsync(Context(Graph(Node("r", AiNodeTypes.Retrieval,
            """{"knowledgeIds":["20"],"rerankModelKey":"chat-main"}"""))), CancellationToken.None);
        var typeIssue = Assert.Single(wrongType.Issues);
        Assert.Equal("node_model_type_invalid", typeIssue.Code);
        Assert.Equal("params.rerankModelKey", typeIssue.Field);

        var ok = await rule.EvaluateAsync(Context(Graph(Node("r", AiNodeTypes.Retrieval,
            """{"knowledgeIds":["20"],"rerankModelKey":"rerank-ok"}"""))), CancellationToken.None);
        Assert.Empty(ok.Issues);
    }

    [Fact]
    public async Task 未注入资产端口时仅做模型与编译检查()
    {
        var rule = new OrchestrationPublishRule([CompilePort()], ModelCatalog([ChatModel()]), []);
        var result = await rule.EvaluateAsync(Context(Graph(
            Node("t", AiNodeTypes.Tool, """{"toolName":"unknown"}"""),
            Node("r", AiNodeTypes.Retrieval, """{"knowledgeIds":["0"]}"""))), CancellationToken.None);

        Assert.Empty(result.Issues);
    }

    private static OrchestrationPublishRule CreateRule(IEnumerable<string>? grantKeys = null,
        IEnumerable<IAiToolCatalog>? tools = null, AiModelCatalogItem[]? models = null,
        IEnumerable<IAiAgentRuntimeReader>? agentReaders = null,
        IEnumerable<IAiMcpServerDirectory>? mcpDirectories = null,
        IEnumerable<IAiKnowledgeCatalog>? knowledgeCatalogs = null)
    {
        var grants = Substitute.For<IAiToolGrantProvider>();
        grants.ListAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<AiToolGrantEntry>>(
            (grantKeys ?? []).Select(key => new AiToolGrantEntry(key, 1)).ToArray()));
        return new OrchestrationPublishRule([CompilePort()], ModelCatalog(models ?? [ChatModel()]), [grants],
            tools, agentReaders, mcpDirectories, knowledgeCatalogs);
    }

    private static IEnumerable<IAiToolCatalog> Tools(params AiToolDescriptor[] items)
    {
        var catalog = Substitute.For<IAiToolCatalog>();
        catalog.ListAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiToolDescriptor>>(items));
        return [catalog];
    }

    private static IAiWorkflowCompilePort CompilePort()
    {
        var port = Substitute.For<IAiWorkflowCompilePort>();
        port.Compile(Arg.Any<AiWorkflowDsl?>())
            .Returns(new AiOrchestrationCompileResult(true, [], "hash", 1, "test"));
        return port;
    }

    private static IAiModelCatalog ModelCatalog(AiModelCatalogItem[] items)
    {
        var catalog = Substitute.For<IAiModelCatalog>();
        foreach (var item in items)
        {
            catalog.FindAsync(item.ModelKey, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<AiModelCatalogItem?>(item));
        }
        return catalog;
    }

    private static AiModelCatalogItem ChatModel()
        => new(200, "chat-main", "主模型", AiModelTypes.Chat, true, true, 30, null,
            SupportsVision: true, SupportsTools: true, SupportsStructuredOutput: true, SupportsReasoning: true);

    private static AiPublishedAgent PublishedAgent(long id, string orchestrationMode)
        => new(id, id + 1, $"agent-{id}", $"子智能体{id}", null, 1, "hash",
            new AiAgentSnapshot("single", "chat-main",
                new AiAgentPromptSnapshot("system.assistant", 1, "提示"),
                new AiAgentModelParameters(), new AiAgentKnowledgeConfig(),
                new AiAgentSkillsConfig(), new AiAgentOrchestrationConfig(),
                new AiAgentBasicConfig(), OrchestrationMode: orchestrationMode),
            []);

    private static AiAgentPublishContext Context(AiWorkflowDsl workflow)
    {
        var agent = SysAiAgent.Create("canary-agent", "测试智能体", null, null);
        agent.Id = SelfAgentId;
        var version = SysAiAgentVersion.CreateDraft(agent.Id, 1, "{}", new string('a', 64));
        version.Id = 21;
        var draft = new AiAgentDraftConfig(AiAgentModes.SingleAgent, "chat-main",
            new AiAgentPromptReference("system.assistant", 1), new AiAgentModelParameters(0.2, 0.9, 2_000),
            new AiAgentKnowledgeConfig(true, 3, 0.4, null, false, []), new AiAgentSkillsConfig(),
            new AiAgentOrchestrationConfig(10, 12_000), new AiAgentBasicConfig("你好", [], [], null, null))
        {
            OrchestrationMode = AiOrchestrationModes.Graph,
            Workflow = workflow
        };
        return new AiAgentPublishContext(agent, version, draft, [], [], []);
    }

    private static AiWorkflowDsl Graph(params AiWorkflowNode[] nodes)
        => new(AiWorkflowDsl.SupportedSchemaVersion, nodes, []);

    private static AiWorkflowNode Node(string id, string type, string parameters)
    {
        using var document = JsonDocument.Parse(parameters);
        return new AiWorkflowNode(id, type, $"{id}-{type}", document.RootElement.Clone());
    }
}
