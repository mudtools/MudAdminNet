using System.Text.Json.Nodes;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Install;
using MudAdmin.Modules.AiOrchestration.Persistence;
using MudAdmin.Modules.AiOrchestration.ReadModels;
using MudAdmin.Modules.AiOrchestration.Templates;
using MudAdmin.Modules.AiOrchestration.Tests.Install;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.AiOrchestration.Tests.Templates;

/// <summary>
/// 「从模板创建」映射：只组装草稿载荷，知识库占位替换、显式覆盖与序列化口径必须与
/// 草稿命令的既有解析链路一致。
/// </summary>
public class AiAgentTemplateApplierTests : IDisposable
{
    private static readonly DateTime UtcNow = new(2026, 12, 23, 3, 4, 5, DateTimeKind.Utc);

    private readonly AiOrchestrationSeedDatabase database = new();
    private readonly AiOrchestrationInstallSeedContributor contributor = new();

    public void Dispose()
    {
        database.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<SysAiAgentTemplate> SeedAsync(string templateKey)
    {
        await contributor.SeedAsync(database.Seed, CancellationToken.None);
        return await database.Fsql.Select<SysAiAgentTemplate>()
            .Where(row => row.TemplateKey == templateKey)
            .FirstAsync(CancellationToken.None);
    }

    private static Dictionary<string, AiWorkflowNode> RetrievalNodes(AiWorkflowDsl workflow)
        => workflow.Nodes.Where(static node => node.Type == AiNodeTypes.Retrieval)
            .ToDictionary(static node => node.NodeId);

    private static string[] KnowledgeIdsOf(AiWorkflowNode node)
        => node.Params!.Value.GetProperty("knowledgeIds")
            .EnumerateArray().Select(element => element.GetString()).ToArray()!;

    [Fact]
    public async Task 套用应生成草稿载荷并把占位知识库替换为请求引用()
    {
        var template = await SeedAsync("deep-research");

        var draft = AiAgentTemplateApplier.BuildDraft(
            template, new AiAgentTemplateApplyRequest(KnowledgeIds: [12, 11, 12, 0]), UtcNow);

        Assert.StartsWith("deep-research-261223030405", draft.AgentKey);
        Assert.Equal("深度研究", draft.Name);
        Assert.Equal(template.Description, draft.Description);
        Assert.Equal([11, 12], draft.KnowledgeIds);

        var config = AiAgentConfigJson.Deserialize<AiAgentDraftConfig>(draft.ConfigJson!);
        Assert.Equal(AiOrchestrationModes.Graph, config.OrchestrationMode);
        var nodes = RetrievalNodes(config.Workflow!);
        Assert.All(nodes.Values, node => Assert.Equal(["11", "12"], KnowledgeIdsOf(node)));
    }

    [Fact]
    public async Task 未传知识库时应保留模板占位且不绑定任何引用()
    {
        var template = await SeedAsync("deep-research");

        var draft = AiAgentTemplateApplier.BuildDraft(template, new AiAgentTemplateApplyRequest(), UtcNow);

        Assert.NotNull(draft.KnowledgeIds);
        Assert.Empty(draft.KnowledgeIds);
        var config = AiAgentConfigJson.Deserialize<AiAgentDraftConfig>(draft.ConfigJson!);
        var nodes = RetrievalNodes(config.Workflow!);
        Assert.All(nodes.Values,
            node => Assert.Equal([AiAgentTemplateSeeds.PlaceholderKnowledgeIdText], KnowledgeIdsOf(node)));
    }

    [Fact]
    public async Task Agentic检索问答模板应替换预召回知识库占位()
    {
        var template = await SeedAsync("agentic-qa");

        var draft = AiAgentTemplateApplier.BuildDraft(
            template, new AiAgentTemplateApplyRequest(KnowledgeIds: [21, 20]), UtcNow);

        Assert.Equal([20, 21], draft.KnowledgeIds);
        var config = AiAgentConfigJson.Deserialize<AiAgentDraftConfig>(draft.ConfigJson!);
        var prefetch = Assert.Single(RetrievalNodes(config.Workflow!).Values);
        Assert.Equal(["20", "21"], KnowledgeIdsOf(prefetch));
    }

    [Fact]
    public async Task 显式覆盖名称标识描述并裁剪首尾空白()
    {
        var template = await SeedAsync("service-ticket");

        var draft = AiAgentTemplateApplier.BuildDraft(template,
            new AiAgentTemplateApplyRequest(" my-key ", " 我的工单助手 ", " 处理客诉 "), UtcNow);

        Assert.Equal("my-key", draft.AgentKey);
        Assert.Equal("我的工单助手", draft.Name);
        Assert.Equal("处理客诉", draft.Description);
    }

    [Fact]
    public async Task 非检索节点参数不得被改写()
    {
        var template = await SeedAsync("deep-research");

        var draft = AiAgentTemplateApplier.BuildDraft(
            template, new AiAgentTemplateApplyRequest(KnowledgeIds: [7]), UtcNow);

        var expected = AiAgentTemplateReadModel.ParseWorkflow(template)!;
        var actual = AiAgentConfigJson.Deserialize<AiAgentDraftConfig>(draft.ConfigJson!).Workflow!;
        foreach (var source in expected.Nodes)
        {
            if (source.Type == AiNodeTypes.Retrieval)
            {
                continue;
            }

            var target = actual.Nodes.Single(node => node.NodeId == source.NodeId);
            Assert.True(JsonNode.DeepEquals(
                    JsonNode.Parse(source.Params?.GetRawText() ?? "null"),
                    JsonNode.Parse(target.Params?.GetRawText() ?? "null")),
                $"节点 {source.NodeId} 的非检索参数被改写");
        }
    }

    [Fact]
    public async Task 配置模式模板不应产出编排图()
    {
        var template = new SysAiAgentTemplate
        {
            Id = 9001L,
            TemplateKey = "plain-config",
            Name = "纯配置模板",
            CanvasCategory = "实验",
            Description = "无编排图",
            OrchestrationMode = "config",
            DslJson = null,
            ConfigJson = AiAgentConfigJson.Serialize(new AiAgentDraftConfig())
        };
        await database.Fsql.Insert(template).ExecuteAffrowsAsync(CancellationToken.None);

        var draft = AiAgentTemplateApplier.BuildDraft(
            template, new AiAgentTemplateApplyRequest(KnowledgeIds: [9]), UtcNow);

        var config = AiAgentConfigJson.Deserialize<AiAgentDraftConfig>(draft.ConfigJson!);
        Assert.Null(config.Workflow);
        Assert.Equal([9], draft.KnowledgeIds);
    }

    [Fact]
    public async Task 声明为图模式但缺少可用编排图的模板应拒绝下发()
    {
        var template = new SysAiAgentTemplate
        {
            Id = 9002L,
            TemplateKey = "broken-graph",
            Name = "坏图模板",
            CanvasCategory = "实验",
            Description = null,
            OrchestrationMode = AiOrchestrationModes.Graph,
            DslJson = "not-json",
            ConfigJson = AiAgentConfigJson.Serialize(new AiAgentDraftConfig())
        };

        var exception = Assert.Throws<ServiceException>(
            () => AiAgentTemplateApplier.BuildDraft(template, new AiAgentTemplateApplyRequest(), UtcNow));

        Assert.Contains("broken-graph", exception.Message);
    }
}
