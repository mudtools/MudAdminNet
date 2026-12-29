using System.Reflection;
using System.Text.Json;

using FreeSql;

using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

using MudAdmin.Api.Composition;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Modules.AiOrchestration.Controllers;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Install;
using MudAdmin.Modules.AiOrchestration.Persistence;
using MudAdmin.Modules.AiOrchestration.ReadModels;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Serialization;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.IntegrationTests.AI;

/// <summary>
/// 模板端点行为用例（免装数据库）：真实 <c>sys_ai_agent_template</c> 映射 + 控制器方法直调，
/// 守护「列表/详情/套用」三条端点的过滤、下发与预填口径，并证明套用不落库。
/// </summary>
[Trait("Category", "Integration")]
public sealed class AiOrchestrationTemplateEndpointTests : IAsyncLifetime
{
    private static readonly string[] ExpectedKnowledgeIds = ["7", "42"];

    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"mudadmin_orch_templates_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;
    private IFreeSql _fsql = null!;
    private AiAgentTemplateController _controller = null!;

    public Task InitializeAsync()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FreeSql:Provider"] = "sqlite",
                ["FreeSql:ConnectionString"] = $"Data Source={_dbPath}",
                ["Encryption:Enabled"] = "false"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddMudAdminInfrastructure(configuration);
        _provider = services.BuildServiceProvider();

        _fsql = _provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        _fsql.CodeFirst.SyncStructure<SysAiAgentTemplate>();
        SeedTemplates();

        _controller = new AiAgentTemplateController(
            new AiAgentTemplateStore(_fsql),
            new FakeTimeProvider(new DateTime(2026, 12, 24, 1, 2, 3, DateTimeKind.Utc)));
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException)
        {
            // 临时库被占用时忽略：不影响用例结论
        }
    }

    [Fact]
    public async Task 模板列表应按主键升序并支持分类过滤()
    {
        var all = await _controller.List(null, CancellationToken.None);
        Assert.True(R.IsSuccess(all));
        Assert.Equal(
            AiAgentTemplateSeeds.All.Select(static seed => seed.TemplateKey),
            all.Data!.Select(static row => row.TemplateKey));

        var filtered = await _controller.List("研究分析", CancellationToken.None);
        Assert.True(R.IsSuccess(filtered));
        var single = Assert.Single(filtered.Data!);
        Assert.Equal("deep-research", single.TemplateKey);
        Assert.NotNull(single.Workflow);
    }

    [Fact]
    public async Task 模板详情应下发完整编排图且缺失时失败()
    {
        var found = await _controller.Preview("report-writer", CancellationToken.None);
        Assert.True(R.IsSuccess(found));
        Assert.Equal("报告生成", found.Data!.Name);
        Assert.Equal(4, found.Data.Workflow!.Nodes.Count);

        var missing = await _controller.Preview("__missing__", CancellationToken.None);
        Assert.True(R.IsError(missing));
    }

    [Fact]
    public async Task 套用应替换占位知识库并生成草稿载荷且不落库()
    {
        var before = await _fsql.Select<SysAiAgentTemplate>().ToListAsync(CancellationToken.None);

        var applied = await _controller.Apply(
            "deep-research",
            new AiAgentTemplateApplyRequest(KnowledgeIds: new long[] { 42, 7 }),
            CancellationToken.None);

        Assert.True(R.IsSuccess(applied));
        var draft = applied.Data!;
        Assert.StartsWith("deep-research-", draft.AgentKey);
        Assert.Equal(new long[] { 7, 42 }, draft.KnowledgeIds);

        var config = AiAgentConfigJson.Deserialize<AiAgentDraftConfig>(draft.ConfigJson!);
        Assert.Equal(AiOrchestrationModes.Graph, config.OrchestrationMode);
        Assert.NotNull(config.Workflow);
        // deep-research 为双路检索，两个检索节点均携带占位知识库，套用后应各自替换为归一化结果。
        var retrievals = config.Workflow.Nodes
            .Where(node => node.Type == AiNodeTypes.Retrieval)
            .ToArray();
        Assert.Equal(2, retrievals.Length);
        foreach (var retrieval in retrievals)
        {
            var knowledgeIds = retrieval.Params!
                .Value.GetProperty("knowledgeIds")
                .EnumerateArray()
                .Select(element => element.GetString())
                .ToArray();
            Assert.Equal(ExpectedKnowledgeIds, knowledgeIds);
        }

        var after = await _fsql.Select<SysAiAgentTemplate>().ToListAsync(CancellationToken.None);
        Assert.Equal(before.Count, after.Count);
    }

    [Fact]
    public async Task 套用应支持覆盖展示字段且空请求回退模板值()
    {
        var custom = await _controller.Apply(
            "text2sql",
            new AiAgentTemplateApplyRequest("my-agent", "我的问数", "说明"),
            CancellationToken.None);
        Assert.True(R.IsSuccess(custom));
        Assert.Equal("my-agent", custom.Data!.AgentKey);
        Assert.Equal("我的问数", custom.Data.Name);
        Assert.Equal("说明", custom.Data.Description);
        Assert.NotNull(custom.Data.KnowledgeIds);
        Assert.Empty(custom.Data.KnowledgeIds);

        var fallback = await _controller.Apply("service-ticket", null, CancellationToken.None);
        Assert.True(R.IsSuccess(fallback));
        Assert.Equal("智能客服工单", fallback.Data!.Name);
        Assert.StartsWith("service-ticket-", fallback.Data.AgentKey);
    }

    [Fact]
    public void 模板端点应落_ai资源组且显式声明权限码()
    {
        var route = typeof(AiAgentTemplateController).GetCustomAttribute<RouteAttribute>()?.Template;
        Assert.Equal("ai/orchestration/templates", route);

        Assert.Contains("ai:template:list", PermissionsOf(nameof(AiAgentTemplateController.List)));
        Assert.Contains("ai:template:list", PermissionsOf(nameof(AiAgentTemplateController.Preview)));
        Assert.Contains("ai:template:list", PermissionsOf(nameof(AiAgentTemplateController.Apply)));
    }

    private static string[] PermissionsOf(string methodName)
        => typeof(AiAgentTemplateController)
            .GetMethod(methodName)!
            .GetCustomAttributes<RequirePermissionAttribute>()
            .SelectMany(attribute => attribute.Permissions)
            .ToArray();

    private void SeedTemplates()
    {
        var now = new DateTime(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc);
        foreach (var seed in AiAgentTemplateSeeds.All)
        {
            _fsql.Insert(new SysAiAgentTemplate
            {
                Id = seed.Id,
                TemplateKey = seed.TemplateKey,
                Name = seed.Name,
                CanvasCategory = seed.CanvasCategory,
                Description = seed.Description,
                OrchestrationMode = seed.OrchestrationMode,
                DslJson = JsonSerializer.Serialize(seed.Workflow, JsonDefaults.Storage),
                ConfigJson = AiAgentConfigJson.Serialize(seed.Config),
                Demo = false,
                CreateBy = SystemConstants.SuperAdminUserId,
                CreateDept = 1761000000000000103L,
                CreateTime = now,
                DelFlag = "0"
            }).ExecuteAffrows();
        }
    }
}
