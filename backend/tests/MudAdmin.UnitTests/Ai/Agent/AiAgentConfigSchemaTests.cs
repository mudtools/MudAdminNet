using System.Globalization;
using System.Text.Json;

using FreeSql;

using Microsoft.Extensions.Time.Testing;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;
using MudAdmin.Application.System.AiAsset;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.Persistence.FreeSql.Persistence.EntityMappings;
using MudAdmin.Persistence.FreeSql.Persistence.Repositories;
using MudAdmin.Persistence.FreeSql.ReadModels.System;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;

using NSubstitute;

using MudAdmin.UnitTests.Testing.TestDoubles;
namespace MudAdmin.UnitTests.Ai.Agent;

public sealed class AiAgentConfigSchemaTests
{
    private static AiAgentDraftConfig ValidConfig() => new(
        "single",
        "chat-main",
        new AiAgentPromptReference("system.assistant", 1),
        new AiAgentModelParameters(0.2, 0.9, 2_000),
        new AiAgentKnowledgeConfig(true, 3, 0.4, null, false, [700, 701]),
        new AiAgentSkillsConfig(["search"], ["9001"]),
        new AiAgentOrchestrationConfig(10, 12_000),
        new AiAgentBasicConfig("你好", ["能做什么？"], ["/help"], null, null));

    [Fact]
    public void Schema应声明2020_12且所有对象禁止额外属性()
    {
        var schema = AiAgentConfigSchema.Create();

        Assert.Equal("https://json-schema.org/draft/2020-12/schema", schema.GetProperty("$schema").GetString());
        Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
        AssertObjectRules(schema);
    }

    [Fact]
    public void Schema边界应与配置归一规则一致()
    {
        var properties = AiAgentConfigSchema.Create().GetProperty("properties");
        var parameters = properties.GetProperty("parameters").GetProperty("properties");
        var prompt = properties.GetProperty("prompt").GetProperty("properties");
        var knowledge = properties.GetProperty("knowledge").GetProperty("properties");
        var orchestration = properties.GetProperty("orchestration").GetProperty("properties");
        var basic = properties.GetProperty("basic").GetProperty("properties");

        Assert.Equal(2, parameters.GetProperty("temperature").GetProperty("maximum").GetDouble());
        Assert.Equal(int.MaxValue, prompt.GetProperty("version").GetProperty("maximum").GetInt32());
        Assert.Equal(1, parameters.GetProperty("topP").GetProperty("maximum").GetDouble());
        Assert.Equal(1_000_000, parameters.GetProperty("maxOutputTokens").GetProperty("maximum").GetInt32());
        Assert.Equal(100, knowledge.GetProperty("ids").GetProperty("maxItems").GetInt32());
        Assert.Equal(50, knowledge.GetProperty("topK").GetProperty("maximum").GetInt32());
        Assert.Equal(2_000, knowledge.GetProperty("noHitReply").GetProperty("maxLength").GetInt32());
        Assert.Equal(50, knowledge.GetProperty("rerankModelKey").GetProperty("maxLength").GetInt32());
        Assert.Equal(200, orchestration.GetProperty("maxMessages").GetProperty("maximum").GetInt32());
        Assert.Equal(1_000_000, orchestration.GetProperty("maxContextChars").GetProperty("maximum").GetInt32());
        Assert.Equal(2_000, basic.GetProperty("openScript").GetProperty("maxLength").GetInt32());
        Assert.Equal(20, basic.GetProperty("openQuestions").GetProperty("maxItems").GetInt32());
        Assert.Equal(20, basic.GetProperty("commands").GetProperty("maxItems").GetInt32());

        var config = ValidConfig();
        AssertValid(config with { Parameters = new AiAgentModelParameters(2, 1, 1_000_000) });
        AssertInvalid(config with { Parameters = new AiAgentModelParameters(2.01, 1, 1_000_000) });
        AssertInvalid(config with { Parameters = new AiAgentModelParameters(0, 0, 1_000_000) });
        AssertInvalid(config with { Parameters = new AiAgentModelParameters(0, 1, 1_000_001) });
        AssertValid(config with { Knowledge = config.Knowledge! with { TopK = 50, Threshold = 1 } });
        AssertInvalid(config with { Knowledge = config.Knowledge! with { TopK = 51 } });
        AssertInvalid(config with { Knowledge = config.Knowledge! with { Threshold = 1.01 } });
        AssertValid(config with { Orchestration = new AiAgentOrchestrationConfig(200, 1_000_000) });
        AssertInvalid(config with { Orchestration = new AiAgentOrchestrationConfig(201, 1_000_000) });
        AssertInvalid(config with { Orchestration = new AiAgentOrchestrationConfig(1, 999) });
        AssertInvalid(config with { Basic = config.Basic! with { OpenScript = new string('x', 2_001) } });
        AssertValid(config with
        {
            Basic = config.Basic! with { OpenQuestions = [new string('x', 500)] }
        });
        AssertInvalid(config with
        {
            Basic = config.Basic! with { OpenQuestions = [new string('x', 501)] }
        });
        AssertInvalid(config with
        {
            Knowledge = config.Knowledge! with { Ids = [0] }
        });
        AssertInvalid(config with
        {
            Knowledge = config.Knowledge! with { Ids = Enumerable.Repeat(700L, 101).ToArray() }
        });
        AssertValid(config with
        {
            Knowledge = config.Knowledge! with { Ids = Enumerable.Repeat(700L, 100).ToArray() }
        });
        AssertValid(config with
        {
            Knowledge = config.Knowledge! with { RerankModelKey = " rerank-main " }
        });
        AssertInvalid(config with
        {
            Knowledge = config.Knowledge! with { RerankModelKey = "Rerank Main" }
        });
        AssertValid(config with
        {
            Skills = config.Skills! with { McpServerIds = ["2", "1", "2"] }
        });
        AssertInvalid(config with
        {
            Skills = config.Skills! with { McpServerIds = ["mcp-docs"] }
        });
        AssertInvalid(config with
        {
            Skills = config.Skills! with { McpServerIds = ["0"] }
        });
    }

    [Fact]
    public void Schema必须声明编排模式与图DSL契约()
    {
        var properties = AiAgentConfigSchema.Create().GetProperty("properties");
        var modeEnum = properties.GetProperty("orchestrationMode").GetProperty("enum")
            .EnumerateArray().Select(node => node!.ValueKind == JsonValueKind.Null ? null : node.GetString())
            .ToArray();

        Assert.Contains("config", modeEnum);
        Assert.Contains("graph", modeEnum);

        var workflow = properties.GetProperty("workflow");
        Assert.Equal(
            ["schemaVersion", "nodes", "edges"],
            workflow.GetProperty("required").EnumerateArray().Select(node => node!.GetString()!).ToArray());
        Assert.False(workflow.GetProperty("additionalProperties").GetBoolean());

        var node = workflow.GetProperty("properties").GetProperty("nodes").GetProperty("items");
        Assert.Equal(
            ["nodeId", "type", "name"],
            node.GetProperty("required").EnumerateArray().Select(item => item!.GetString()!).ToArray());
        var edge = workflow.GetProperty("properties").GetProperty("edges").GetProperty("items");
        Assert.Equal(
            ["from", "to", "kind"],
            edge.GetProperty("required").EnumerateArray().Select(item => item!.GetString()!).ToArray());
    }

    [Fact]
    public void 草稿与发布快照必须保留编排模式与图DSL()
    {
        var dsl = new AiWorkflowDsl(
            AiWorkflowDsl.SupportedSchemaVersion,
            [new AiWorkflowNode("begin", AiNodeTypes.Begin, "开始"),
             new AiWorkflowNode("answer", AiNodeTypes.Message, "答复", null, "答复用户")],
            [new AiWorkflowEdge("begin", "answer", AiEdgeKinds.Sequential)]);
        var config = ValidConfig() with { OrchestrationMode = AiOrchestrationModes.Graph, Workflow = dsl };
        var prompt = SysAiPrompt.Create("system.assistant", "系统助手", "冻结正文", null);

        var (draftJson, _) = AiAgentConfigCodec.SerializeDraft(config);
        var draft = AiAgentConfigJson.Deserialize<AiAgentDraftConfig>(draftJson);
        Assert.Equal(AiOrchestrationModes.Graph, draft.OrchestrationMode);
        Assert.Equal(["begin", "answer"], draft.Workflow!.Nodes.Select(node => node.NodeId));

        var (snapshotJson, _) = AiAgentConfigCodec.Freeze(config, prompt);
        var snapshot = AiAgentConfigJson.Deserialize<AiAgentSnapshot>(snapshotJson);
        Assert.Equal(AiOrchestrationModes.Graph, snapshot.OrchestrationMode);
        Assert.Equal(["begin", "answer"], snapshot.Workflow!.Nodes.Select(node => node.NodeId));
        Assert.Equal(AiEdgeKinds.Sequential, snapshot.Workflow.Edges.Single().Kind);
    }

    [Fact]
    public void graph模式缺少图DSL必须在归一阶段拒绝()
    {
        var config = ValidConfig() with { OrchestrationMode = AiOrchestrationModes.Graph };

        Assert.Throws<ServiceException>(() => AiAgentConfigCodec.SerializeDraft(config));
    }

    [Fact]
    public void Schema不得暴露模型密钥或连接信息()
    {
        var names = new List<string>();
        CollectNames(AiAgentConfigSchema.Create(), names);

        Assert.DoesNotContain(names, name => name.Contains("apiKey", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, name => name.Contains("connection", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(names, name => name.Contains("baseUrl", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Schema不得暴露未实现的检索与多智能体字段()
    {
        var names = new List<string>();
        CollectNames(AiAgentConfigSchema.Create(), names);

        Assert.DoesNotContain("webSearch", names);
        Assert.DoesNotContain("multiAgent", names);
    }

    [Fact]
    public void 草稿与发布快照必须剥离知识及MCP引用并保留交互配置()
    {
        var basic = new AiAgentBasicConfig("你好", ["能做什么？"], ["/help"],
            new AiAgentQuestionRecommend(false, "按运维场景推荐"), "/assets/assistant.png");
        var config = ValidConfig() with { Basic = basic };
        var prompt = SysAiPrompt.Create("system.assistant", "系统助手", "冻结正文", null);

        var (draftJson, _) = AiAgentConfigCodec.SerializeDraft(config);
        using var draft = JsonDocument.Parse(draftJson);
        Assert.False(draft.RootElement.GetProperty("knowledge").TryGetProperty("ids", out _));
        Assert.False(draft.RootElement.GetProperty("skills").TryGetProperty("mcpServerIds", out _));

        var (snapshotJson, _) = AiAgentConfigCodec.Freeze(config, prompt);
        var snapshot = AiAgentConfigJson.Deserialize<AiAgentSnapshot>(snapshotJson);
        Assert.Null(snapshot.Knowledge.Ids);
        Assert.Null(snapshot.Skills.McpServerIds);
        Assert.Equal(basic.OpenScript, snapshot.Basic.OpenScript);
        Assert.Equal(basic.OpenQuestions, snapshot.Basic.OpenQuestions);
        Assert.Equal(basic.Commands, snapshot.Basic.Commands);
        Assert.Equal(basic.QuestionRecommend, snapshot.Basic.QuestionRecommend);
        Assert.Equal(basic.BackgroundImg, snapshot.Basic.BackgroundImg);
    }

    [Fact]
    public void 运行时MCP工具裁剪必须只使用关系表回填()
    {
        var snapshot = new AiAgentSnapshot("single", "chat-main",
            new AiAgentPromptSnapshot("system.assistant", 1, "正文"),
            new AiAgentModelParameters(), new AiAgentKnowledgeConfig(),
            new AiAgentSkillsConfig(["search"]), new AiAgentOrchestrationConfig(),
            new AiAgentBasicConfig());
        var agent = new AiPublishedAgent(1, 2, "test-agent", "测试", null, 1, "hash", snapshot,
            [700], ["9001"]);

        Assert.Null(agent.Config.Skills.McpServerIds);
        Assert.Equal(["9001"], agent.RuntimeSkills.McpServerIds);
    }

    [Fact]
    public void 草稿JSON必须拒绝未知字段()
    {
        var json = """
            {
              "mode": "single",
              "modelKey": "chat-main",
              "prompt": { "promptKey": "system.assistant", "version": 1 },
              "basic": { "backgroundImgg": "/ignored.png" }
            }
            """;

        var error = Assert.Throws<ServiceException>(() => AiAgentConfigCodec.Parse(new SysAiAgentDraftBo
        {
            ConfigJson = json
        }));

        Assert.Contains("backgroundImgg", error.Message);
    }

    [Fact]
    public void 仅提示词引用未变化时保留冻结正文()
    {
        var config = ValidConfig();
        var frozen = new AiAgentPromptSnapshot("system.assistant", 1, "冻结正文");

        var preserved = AiAgentConfigCodec.SerializeDraft(config, frozen);
        var changedVersion = AiAgentConfigCodec.SerializeDraft(
            config with { Prompt = new AiAgentPromptReference("system.assistant", 2) }, frozen);
        var changedKey = AiAgentConfigCodec.SerializeDraft(
            config with { Prompt = new AiAgentPromptReference("system.other", 1) }, frozen);

        Assert.Equal("冻结正文", AiAgentConfigCodec.GetFrozenPrompt(preserved.Json)!.Content);
        Assert.Null(AiAgentConfigCodec.GetFrozenPrompt(changedVersion.Json));
        Assert.Null(AiAgentConfigCodec.GetFrozenPrompt(changedKey.Json));
    }

    [Fact]
    public void 草稿入参仍应解析出两类关系引用()
    {
        var parsed = AiAgentConfigCodec.Parse(new SysAiAgentDraftBo { Config = ValidConfig() });

        Assert.Equal([700, 701], parsed.Knowledge!.Ids);
        Assert.Equal(["9001"], parsed.Skills!.McpServerIds);
    }

    [Fact]
    public void 只回填一类引用时另一类仍按草稿语义处理()
    {
        var config = ValidConfig() with
        {
            Mode = AiAgentModes.Hierarchical,
            Orchestration = new AiAgentOrchestrationConfig(10, 12_000),
            Skills = new AiAgentSkillsConfig(["search"], ["9001"])
        };

        var subAgentOnly = AiAgentConfigCodec.Parse(
            new SysAiAgentDraftBo { Config = config }, subAgentIds: [3, 1]);
        Assert.Equal([1, 3], subAgentOnly.Orchestration!.SubAgentIds);
        Assert.Null(subAgentOnly.Skills!.SkillVersionIds);

        Assert.Throws<ServiceException>(() => AiAgentConfigCodec.Parse(
            new SysAiAgentDraftBo { Config = config }, skillVersionIds: [5]));
    }

    private static void AssertValid(AiAgentDraftConfig config)
        => _ = AiAgentConfigCodec.SerializeDraft(config);

    private static void AssertInvalid(AiAgentDraftConfig config)
        => Assert.ThrowsAny<Exception>(() => AiAgentConfigCodec.SerializeDraft(config));

    private static void AssertObjectRules(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty("type", out var type)
                && (type.ValueKind == JsonValueKind.String && type.GetString() == "object"
                    || type.ValueKind == JsonValueKind.Array
                    && type.EnumerateArray().Any(item => item.ValueKind == JsonValueKind.String
                        && item.GetString() == "object")))
            {
                // 封闭对象必须禁止未声明字段：要么整体 false，要么对字典值给出封闭子模式（等价且更严格）
                Assert.True(element.TryGetProperty("additionalProperties", out var additional)
                            && (additional.ValueKind == JsonValueKind.False
                                || additional.ValueKind == JsonValueKind.Object));
            }
            foreach (var property in element.EnumerateObject())
            {
                AssertObjectRules(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                AssertObjectRules(item);
            }
        }
    }

    private static void CollectNames(JsonElement element, ICollection<string> names)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                names.Add(property.Name);
                CollectNames(property.Value, names);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                CollectNames(item, names);
            }
        }
    }
}
