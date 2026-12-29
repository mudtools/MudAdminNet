using MudAdmin.Api.Contracts.AI;
using MudAdmin.Infrastructure.Abstractions.Install;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Dsl;
using MudAdmin.Modules.AiOrchestration.Install;
using MudAdmin.Modules.AiOrchestration.Tests;
using MudAdmin.Seeding;

namespace MudAdmin.Modules.AiOrchestration.Tests.Install;

/// <summary>
/// 内置模板种子用例：目录合规、九套 DSL 全量过编译、声明数据过校验、落库幂等与漂移回写。
/// </summary>
public sealed class AiOrchestrationInstallSeedContributorTests
{
    private readonly AiWorkflowCompiler _compiler = AiWorkflowCompilerForTest.Create();

    private readonly AiOrchestrationInstallSeedContributor _contributor = new();

    [Fact]
    public void 内置模板应为九套且字段长度合规()
    {
        var templates = AiAgentTemplateSeeds.All;

        Assert.Equal(9, templates.Count);
        Assert.Equal(templates.Select(static template => template.Id).Distinct().Count(), templates.Count);
        Assert.All(templates, static template =>
        {
            Assert.True(template.Id >= AiAgentTemplateSeeds.TemplateIdSeed);
            Assert.True(template.TemplateKey.Length <= SysAiAgentTemplate.TemplateKeyMaxLength);
            Assert.True(template.Name.Length <= SysAiAgentTemplate.NameMaxLength);
            Assert.True(template.CanvasCategory.Length <= SysAiAgentTemplate.CanvasCategoryMaxLength);
            Assert.True(template.Description.Length <= SysAiAgentTemplate.DescriptionMaxLength);
            Assert.Equal(AiOrchestrationModes.Graph, template.OrchestrationMode);
        });
    }

    [Fact]
    public void 全部内置模板DSL应通过编译器()
    {
        foreach (var template in AiAgentTemplateSeeds.All)
        {
            var result = _compiler.Compile(template.Workflow);

            Assert.True(result.Success,
                $"{template.TemplateKey} 编译失败：{string.Join("；", result.Issues.Select(static issue => issue.Message))}");
            Assert.Equal(AiWorkflowDsl.SupportedSchemaVersion, result.SchemaVersion);
            Assert.Equal(AiWorkflowDslCodec.CompilerVersion, result.CompilerVersion);
        }
    }

    [Fact]
    public void 新增P0模板应挂载预期工具与并行子图()
    {
        var byKey = AiAgentTemplateSeeds.All.ToDictionary(static seed => seed.TemplateKey);

        Assert.Equal(["web_search", "web_fetch"], ToolNamesOf(byKey["web-research"].Workflow, AiNodeTypes.Agent));
        Assert.Equal(["query_sql", "execute_code"], ToolNamesOf(byKey["data-analyst"].Workflow, AiNodeTypes.Agent));

        var batch = byKey["batch-analysis"].Workflow;
        var parallel = Assert.Single(batch.Nodes, static node => node.Type == AiNodeTypes.Parallel);
        Assert.Equal(2, batch.Nodes.Count(node => node.ParentId == parallel.NodeId));
        var fetch = Assert.Single(batch.Nodes, static node => node.Type == AiNodeTypes.Tool);
        Assert.Equal("web_fetch", fetch.Params!.Value.GetProperty("toolName").GetString());

        var qa = byKey["agentic-qa"].Workflow;
        Assert.Equal(["search_knowledge", "read_chunk", "grep_chunks", "search_metadata"],
            ToolNamesOf(qa, AiNodeTypes.Agent));
        var prefetch = Assert.Single(qa.Nodes, static node => node.Type == AiNodeTypes.Retrieval);
        Assert.Equal([AiAgentTemplateSeeds.PlaceholderKnowledgeIdText],
            prefetch.Params!.Value.GetProperty("knowledgeIds").EnumerateArray()
                .Select(static element => element.GetString()!).ToArray());
    }

    private static string[] ToolNamesOf(AiWorkflowDsl workflow, string nodeType)
        => workflow.Nodes.Where(node => node.Type == nodeType)
            .SelectMany(static node => node.Params!.Value.GetProperty("toolNames").EnumerateArray()
                .Select(static element => element.GetString()!))
            .ToArray();

    [Fact]
    public void 模块声明应通过安装种子校验并登记ID段()
    {
        var bundle = new SeedBundle(_contributor.ModuleName, _contributor.GetSeedData(), _contributor.IdRange);
        var result = InstallSeedValidator.Validate([bundle]);

        Assert.Empty(result.Errors);
        Assert.DoesNotContain(result.Warnings, static warning => warning.Contains("未在 ID 段分配表登记"));
        Assert.NotNull(_contributor.IdRange);
        Assert.True(_contributor.IdRange.MenuFrom < _contributor.IdRange.MenuTo);
        Assert.Equal(140, _contributor.Order);
        Assert.Equal("AiOrchestration", _contributor.ModuleName);
    }

    [Fact]
    public async Task 首次落库应写入九套模板且可原样复编译()
    {
        using var database = new AiOrchestrationSeedDatabase();

        var summary = await _contributor.SeedAsync(database.Seed, CancellationToken.None);

        Assert.NotNull(summary);
        Assert.Contains("9 新增", summary);
        var rows = await database.Seed.QueryAsync<SysAiAgentTemplate>(_ => true, ct: CancellationToken.None);
        Assert.Equal(AiAgentTemplateSeeds.All.Count, rows.Count);

        foreach (var template in AiAgentTemplateSeeds.All)
        {
            var row = rows.Single(row => row.TemplateKey == template.TemplateKey);
            Assert.Equal(template.Id, row.Id);
            Assert.Equal("0", row.DelFlag);
            Assert.False(row.Demo);
            Assert.Equal(1, row.Version);

            var storedDsl = AiAgentConfigJson.Deserialize<AiWorkflowDsl>(row.DslJson!);
            var recompiled = _compiler.Compile(storedDsl);
            Assert.True(recompiled.Success);
            Assert.Equal(AiWorkflowDslCodec.SemanticHash(template.Workflow), recompiled.SemanticHash);

            var config = AiAgentConfigJson.Deserialize<AiAgentDraftConfig>(row.ConfigJson);
            Assert.NotNull(config.Workflow);
            Assert.Equal(AiOrchestrationModes.Graph, config.OrchestrationMode);
            Assert.Equal(
                AiWorkflowDslCodec.SemanticHash(template.Workflow),
                AiWorkflowDslCodec.SemanticHash(config.Workflow));
        }
    }

    [Fact]
    public async Task 重复执行应保持幂等()
    {
        using var database = new AiOrchestrationSeedDatabase();
        await _contributor.SeedAsync(database.Seed, CancellationToken.None);

        var second = await _contributor.SeedAsync(database.Seed, CancellationToken.None);

        Assert.NotNull(second);
        Assert.Contains("0 新增、0 更新", second);
        var rows = await database.Seed.QueryAsync<SysAiAgentTemplate>(
            _ => true, includeDeleted: true, ct: CancellationToken.None);
        Assert.Equal(AiAgentTemplateSeeds.All.Count, rows.Count);
    }

    [Fact]
    public async Task 字段漂移与逻辑删除应由补种回写恢复()
    {
        using var database = new AiOrchestrationSeedDatabase();
        await _contributor.SeedAsync(database.Seed, CancellationToken.None);

        var template = AiAgentTemplateSeeds.All[0];
        await database.Seed.UpdateAsync<SysAiAgentTemplate>(
            row => row.TemplateKey == template.TemplateKey,
            row => row
                .Set(static item => item.Name, "被改坏的名称")
                .Set(static item => item.DelFlag, "2"),
            includeDeleted: true,
            ct: CancellationToken.None);

        var summary = await _contributor.SeedAsync(database.Seed, CancellationToken.None);

        Assert.NotNull(summary);
        Assert.Contains("0 新增、1 更新", summary);
        var revived = (await database.Seed.QueryAsync<SysAiAgentTemplate>(
            row => row.TemplateKey == template.TemplateKey, includeDeleted: true, ct: CancellationToken.None)).Single();
        Assert.Equal(template.Name, revived.Name);
        Assert.Equal("0", revived.DelFlag);
    }

    [Fact]
    public async Task 种子不得触碰非内置模板行()
    {
        using var database = new AiOrchestrationSeedDatabase();
        var custom = new SysAiAgentTemplate
        {
            Id = AiAgentTemplateSeeds.TemplateIdSeed + 100,
            TemplateKey = "custom-template",
            Name = "用户自建模板",
            CanvasCategory = "自定义",
            Description = "不应被种子改写",
            OrchestrationMode = AiOrchestrationModes.Graph,
            DslJson = null,
            ConfigJson = "{}",
            DelFlag = "0",
            Version = 1
        };
        await database.Seed.InsertAsync([custom], CancellationToken.None);

        await _contributor.SeedAsync(database.Seed, CancellationToken.None);

        var stored = (await database.Seed.QueryAsync<SysAiAgentTemplate>(
            _ => true, includeDeleted: true, ct: CancellationToken.None)).Single(row => row.TemplateKey == "custom-template");
        Assert.Equal("用户自建模板", stored.Name);
        var visible = await database.Seed.QueryAsync<SysAiAgentTemplate>(_ => true, ct: CancellationToken.None);
        Assert.Equal(10, visible.Count);
    }
}
