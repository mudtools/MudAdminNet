using System.Text.Json;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.AI;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Workflow;
using MudAdmin.Application.AI;
using MudAdmin.Application.AI.Ports;
using MudAdmin.AI;
using MudAdmin.AI.Tools;
using MudAdmin.AI.Workflow;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

using MudAdmin.AI.Tools.Sources;
namespace MudAdmin.IntegrationTests.AI;

/// <summary>
/// AI 工具治理测试（docs/需求说明-05-AI.md）：
/// 默认拒绝、角色白名单命中、超管旁路、内置工具豁免、MCP 按服务授权隔离，以及覆盖式保存命令的校验。
/// 全部离线：工具函数用桩 AIFunction，授权读取用内存实现。
/// </summary>
[Trait("Category", "Component")]
public class AiToolCatalogTests
{
    private const long RoleId = 100;
    private const long OtherRoleId = 200;
    private const string McpToolName = "search_docs";

    [Fact]
    public async Task E2_非超管且未授权时业务工具不可见()
    {
        var catalog = BuildCatalog(granted: []);

        var names = await VisibleNamesAsync(catalog, isSuperAdmin: false, [RoleId]);

        Assert.Contains("get_current_user", names);
        Assert.DoesNotContain(AiToolCatalog.DepartmentTreeToolName, names);
        Assert.DoesNotContain(AiToolCatalog.SearchUsersToolName, names);
        Assert.DoesNotContain(AiToolCatalog.DictItemsToolName, names);
    }

    [Fact]
    public async Task E2_角色白名单命中时业务工具可见()
    {
        var catalog = BuildCatalog(granted: [AiToolKeys.Business(AiToolCatalog.SearchUsersToolName)]);

        var names = await VisibleNamesAsync(catalog, isSuperAdmin: false, [RoleId]);

        Assert.Contains(AiToolCatalog.SearchUsersToolName, names);
        Assert.DoesNotContain(AiToolCatalog.DepartmentTreeToolName, names);
    }

    [Fact]
    public async Task E2_超管旁路可见全部业务工具()
    {
        var catalog = BuildCatalog(granted: []);

        var names = await VisibleNamesAsync(catalog, isSuperAdmin: true, []);

        Assert.Contains(AiToolCatalog.DepartmentTreeToolName, names);
        Assert.Contains(AiToolCatalog.SearchUsersToolName, names);
        Assert.Contains(AiToolCatalog.DictItemsToolName, names);
    }

    [Fact]
    public async Task E2_内置与业务工具使用稳定授权键并标记是否需授权()
    {
        var catalog = BuildCatalog(granted: []);

        var tools = await catalog.ListAsync();

        var builtin = tools.Single(tool => tool.Name == "get_current_user");
        Assert.Equal(AiToolKeys.Builtin("get_current_user"), builtin.ToolKey);
        Assert.False(builtin.RequiresGrant);
        Assert.Equal("当前用户信息", builtin.DisplayName);

        var business = tools.Single(tool => tool.Name == AiToolCatalog.DepartmentTreeToolName);
        Assert.Equal(AiToolKeys.Business(AiToolCatalog.DepartmentTreeToolName), business.ToolKey);
        Assert.True(business.RequiresGrant);
        Assert.Equal("部门查询", business.DisplayName);
    }

    [Fact]
    public async Task E2_同名工具只保留一份定义()
    {
        var duplicate = AIFunctionFactory.Create((Func<string>)GetServerTime, "get_server_time", "重复定义");
        var catalog = BuildCatalog(granted: [],
            builtinFunctions: [BuiltinCurrentUser(), BuiltinServerTime(), duplicate]);

        var names = await VisibleNamesAsync(catalog, isSuperAdmin: true, []);

        Assert.Equal(1, names.Count(name => name == "get_server_time"));
    }

    [Fact]
    public async Task E2_MCP工具默认拒绝且超管旁路()
    {
        var catalog = BuildCatalog(granted: [], mcpTools: BuildMcpTools());

        var tools = await catalog.ListAsync();
        var mcpTools = tools.Where(tool => tool.Source == "MCP").ToArray();
        Assert.Equal(2, mcpTools.Length);
        Assert.All(mcpTools, tool => Assert.True(tool.RequiresGrant));
        // 外部 MCP 工具未登记显示名：回退为工具名本身，管理端不出现空白
        Assert.All(mcpTools, tool => Assert.Equal(tool.Name, tool.DisplayName));
        Assert.Contains(mcpTools, tool => tool.ToolKey == AiToolKeys.Mcp("1001", McpToolName));
        Assert.Contains(mcpTools, tool => tool.ToolKey == AiToolKeys.Mcp("1002", McpToolName));

        var userNames = await VisibleNamesAsync(catalog, isSuperAdmin: false, [RoleId]);
        Assert.DoesNotContain(McpToolName, userNames);

        var adminNames = await VisibleNamesAsync(catalog, isSuperAdmin: true, []);
        Assert.Equal(2, adminNames.Count(name => name == McpToolName));
    }

    [Fact]
    public async Task E1_批量差集授权应校验并合并同工具请求后交给仓储()
    {
        var grants = Substitute.For<IAiToolGrantProvider>();
        grants.ApplyDeltasAsync(Arg.Any<IReadOnlyCollection<AiToolGrantDelta>>(), Arg.Any<CancellationToken>())
            .Returns(new AiToolGrantDeltaSummary(1, 1, 1));
        var handler = new ApplyAiToolGrantDeltaCommandHandler(BuildCatalog(granted: []), grants,
            StubDirectory([RoleId]), AiToolTestBootstrap.NullLog<ApplyAiToolGrantDeltaCommandHandler>());
        var toolKey = AiToolKeys.Business(AiToolCatalog.SearchUsersToolName);

        var result = await handler.Handle(new ApplyAiToolGrantDeltaCommand([
            new AiToolGrantDeltaItem(toolKey, [RoleId], null),
            new AiToolGrantDeltaItem(toolKey, null, [OtherRoleId])
        ]), CancellationToken.None);

        Assert.Equal(new AiToolGrantDeltaResult(1, 1, 1), result);
        await grants.Received(1).ApplyDeltasAsync(
            Arg.Is<IReadOnlyCollection<AiToolGrantDelta>>(list => list.Count == 1
                && list.First().ToolKey == toolKey
                && list.First().AddRoleIds.SequenceEqual(new long[] { RoleId })
                && list.First().RemoveRoleIds.SequenceEqual(new long[] { OtherRoleId })),
            Arg.Any<CancellationToken>());
    }

    public static TheoryData<string> InvalidDeltaCases => new()
    {
        "empty",
        "overlap",
        "crossItemOverlap",
        "nonPositiveRole",
        "builtin",
        "unknownTool",
        "disabledRole"
    };

    [Theory]
    [MemberData(nameof(InvalidDeltaCases))]
    public async Task E1_批量差集授权非法输入应拒绝且不调用仓储(string scenario)
    {
        var grants = Substitute.For<IAiToolGrantProvider>();
        var handler = new ApplyAiToolGrantDeltaCommandHandler(BuildCatalog(granted: [], mcpTools: BuildMcpTools()),
            grants, StubDirectory([RoleId]), AiToolTestBootstrap.NullLog<ApplyAiToolGrantDeltaCommandHandler>());
        var toolKey = AiToolKeys.Business(AiToolCatalog.SearchUsersToolName);
        AiToolGrantDeltaItem[] items = scenario switch
        {
            "empty" => [],
            "overlap" => [new AiToolGrantDeltaItem(toolKey, [RoleId], [RoleId])],
            "crossItemOverlap" => [new AiToolGrantDeltaItem(toolKey, [RoleId], null),
                new AiToolGrantDeltaItem(toolKey, null, [RoleId])],
            "nonPositiveRole" => [new AiToolGrantDeltaItem(toolKey, [0], null)],
            "builtin" => [new AiToolGrantDeltaItem(AiToolKeys.Builtin("get_current_user"), [RoleId], null)],
            "unknownTool" => [new AiToolGrantDeltaItem(AiToolKeys.Business("not_exists"), [RoleId], null)],
            _ => [new AiToolGrantDeltaItem(toolKey, [OtherRoleId], null)]
        };

        await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new ApplyAiToolGrantDeltaCommand(items), CancellationToken.None));

        await grants.DidNotReceive().ApplyDeltasAsync(Arg.Any<IReadOnlyCollection<AiToolGrantDelta>>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task E1_批量差集授权超工具数量上限应拒绝且不调用仓储()
    {
        var grants = Substitute.For<IAiToolGrantProvider>();
        var handler = new ApplyAiToolGrantDeltaCommandHandler(BuildCatalog(granted: []), grants,
            StubDirectory([RoleId]), AiToolTestBootstrap.NullLog<ApplyAiToolGrantDeltaCommandHandler>());
        var items = Enumerable.Range(0, 101)
            .Select(index => new AiToolGrantDeltaItem($"business:tool_{index}", [RoleId], null))
            .ToArray();

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new ApplyAiToolGrantDeltaCommand(items), CancellationToken.None));

        Assert.Contains("100", ex.Message);
        await grants.DidNotReceive().ApplyDeltasAsync(Arg.Any<IReadOnlyCollection<AiToolGrantDelta>>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task E2_跨MCP服务同名工具授权互不影响()
    {
        var firstKey = AiToolKeys.Mcp("1001", McpToolName);
        var secondKey = AiToolKeys.Mcp("1002", McpToolName);

        var firstCatalog = BuildCatalog(granted: [firstKey], mcpTools: BuildMcpTools());
        var firstFunctions = await VisibleFunctionsAsync(firstCatalog, isSuperAdmin: false, [RoleId]);
        var firstVisible = Assert.Single(firstFunctions, function => function.Description == "服务甲");
        Assert.NotEqual(McpToolName, firstVisible.Name);

        var secondCatalog = BuildCatalog(granted: [secondKey], mcpTools: BuildMcpTools());
        var secondFunctions = await VisibleFunctionsAsync(secondCatalog, isSuperAdmin: false, [RoleId]);
        var secondVisible = Assert.Single(secondFunctions, function => function.Description == "服务乙");
        Assert.NotEqual(McpToolName, secondVisible.Name);
    }

    [Fact]
    public async Task E2_跨MCP服务同名工具必须使用不同运行期名称且保留原调度语义()
    {
        var catalog = BuildCatalog(granted: [AiToolKeys.Mcp("1001", McpToolName),
            AiToolKeys.Mcp("1002", McpToolName)], mcpTools: BuildMcpTools());

        var functions = (await VisibleFunctionsAsync(catalog, isSuperAdmin: false, [RoleId]))
            .Where(function => function.Description is "服务甲" or "服务乙").ToArray();

        Assert.Equal(2, functions.Length);
        Assert.Equal(2, functions.Select(function => function.Name).Distinct(StringComparer.Ordinal).Count());
        Assert.All(functions, function => Assert.NotEqual(McpToolName, function.Name));
        Assert.All(functions, function => Assert.Equal("object", function.JsonSchema.GetProperty("type").GetString()));
        foreach (var function in functions)
        {
            var result = await function.InvokeAsync(new AIFunctionArguments(), CancellationToken.None);
            var text = Assert.IsType<JsonElement>(result).GetString();
            Assert.Equal(function.Description, text);
        }
    }

    [Fact]
    public async Task E2_跨MCP服务同名工具在目录与授权清单中保持两项()
    {
        var firstKey = AiToolKeys.Mcp("1001", McpToolName);
        var secondKey = AiToolKeys.Mcp("1002", McpToolName);
        var provider = new StubToolGrantProvider([], [
            new AiToolGrantEntry(firstKey, RoleId),
            new AiToolGrantEntry(firstKey, RoleId),
            new AiToolGrantEntry(secondKey, OtherRoleId),
        ]);
        var catalog = BuildCatalog(granted: [], mcpTools: BuildMcpTools(), grantProvider: provider);
        var directory = StubDirectory([RoleId, OtherRoleId], new Dictionary<long, string>
        {
            [RoleId] = "角色甲",
            [OtherRoleId] = "角色乙"
        });
        var handler = new GetAiToolListQueryHandler(catalog, provider, directory);

        var result = await handler.Handle(new GetAiToolListQuery(), CancellationToken.None);

        var mcpItems = result.Items.Where(item => item.CategoryCode == AiToolCategories.Mcp).ToArray();
        Assert.Equal(2, mcpItems.Length);
        var firstItem = mcpItems.Single(item => item.ToolKey == firstKey);
        var secondItem = mcpItems.Single(item => item.ToolKey == secondKey);
        Assert.Equal(McpToolName, firstItem.Name);
        Assert.Equal(McpToolName, secondItem.Name);
        Assert.Equal(AiToolEffectKinds.External, firstItem.EffectKind);
        Assert.Equal("1001", firstItem.GroupKey);
        Assert.Equal("服务甲", firstItem.GroupName);
        Assert.Equal("1002", secondItem.GroupKey);
        var firstGrant = Assert.Single(firstItem.RoleGrants);
        Assert.Equal(RoleId, firstGrant.RoleId);
        Assert.Equal("角色甲", firstGrant.RoleName);
        Assert.Equal("enabled", firstGrant.State);
        Assert.Equal(OtherRoleId, Assert.Single(secondItem.RoleGrants).RoleId);

        // 管理端列表必须带显示名（工具名称列），并与工具目录同口径
        Assert.Equal("当前用户信息", result.Items.Single(item => item.Name == "get_current_user").DisplayName);
    }

    [Fact]
    public async Task E1_工具清单应区分启用停用与已删除角色授权()
    {
        const long disabledRoleId = 301;
        const long missingRoleId = 302;
        var toolKey = AiToolKeys.Business(AiToolCatalog.SearchUsersToolName);
        var provider = new StubToolGrantProvider([], [
            new AiToolGrantEntry(toolKey, missingRoleId),
            new AiToolGrantEntry(toolKey, RoleId),
            new AiToolGrantEntry(toolKey, disabledRoleId)
        ]);
        var catalog = BuildCatalog(granted: [], grantProvider: provider);
        var directory = StubDirectory([RoleId], new Dictionary<long, string>
        {
            [RoleId] = "启用角色",
            [disabledRoleId] = "停用角色"
        });
        var handler = new GetAiToolListQueryHandler(catalog, provider, directory);

        var result = await handler.Handle(new GetAiToolListQuery(), CancellationToken.None);

        var item = result.Items.Single(entry => entry.ToolKey == toolKey);
        Assert.Equal(AiToolCategories.Business, item.CategoryCode);
        Assert.Equal(AiToolEffectKinds.Read, item.EffectKind);
        Assert.Collection(item.RoleGrants,
            first =>
            {
                Assert.Equal(RoleId, first.RoleId);
                Assert.Equal("启用角色", first.RoleName);
                Assert.Equal("enabled", first.State);
            },
            second =>
            {
                Assert.Equal(disabledRoleId, second.RoleId);
                Assert.Equal("停用角色", second.RoleName);
                Assert.Equal("disabled", second.State);
            },
            third =>
            {
                Assert.Equal(missingRoleId, third.RoleId);
                Assert.Null(third.RoleName);
                Assert.Equal("missing", third.State);
            });
    }

    [Fact]
    public void 工具来源大类应覆盖全部登记前缀并对未知前缀抛错()
    {
        Assert.Equal(8, AiToolCategories.All.Count);
        Assert.Equal(AiToolCategories.Builtin, AiToolCategories.Resolve(AiToolKeys.Builtin("get_current_user")));
        Assert.Equal(AiToolCategories.Business, AiToolCategories.Resolve(AiToolKeys.Business("search_documents")));
        Assert.Equal(AiToolCategories.Agent, AiToolCategories.Resolve(AiToolKeys.Agent(7)));
        Assert.Equal(AiToolCategories.Skill, AiToolCategories.Resolve(AiToolKeys.Skill("demo")));
        Assert.Equal(AiToolCategories.Skill, AiToolCategories.Resolve(AiToolKeys.SkillResourceRead));
        Assert.Equal(AiToolCategories.Retrieval, AiToolCategories.Resolve(AiToolKeys.Retrieval("search_knowledge")));
        Assert.Equal(AiToolCategories.Information, AiToolCategories.Resolve(AiToolKeys.Web("web_search")));
        Assert.Equal(AiToolCategories.Information, AiToolCategories.Resolve(AiToolKeys.SqlQuery));
        Assert.Equal(AiToolCategories.Sandbox, AiToolCategories.Resolve(AiToolKeys.SandboxExecuteCode));
        Assert.Equal(AiToolCategories.Mcp, AiToolCategories.Resolve(AiToolKeys.Mcp("1001", "tool")));
        Assert.Throws<ArgumentException>(() => AiToolCategories.Resolve("custom:unknown"));
    }

    [Fact]
    public async Task E1_真实目录全部工具来源分类可解析且效果类型已声明()
    {
        var catalog = BuildCatalog(granted: [], mcpTools: BuildMcpTools());

        var descriptors = await catalog.ListAsync(CancellationToken.None);

        Assert.NotEmpty(descriptors);
        Assert.All(descriptors, descriptor =>
        {
            Assert.Contains(AiToolCategories.Resolve(descriptor.ToolKey), AiToolCategories.All);
            Assert.False(string.IsNullOrWhiteSpace(descriptor.EffectKind));
        });
        Assert.Equal(AiToolEffectKinds.External,
            descriptors.Single(descriptor => descriptor.ToolKey == AiToolKeys.Mcp("1001", McpToolName)).EffectKind);
        Assert.Equal(AiToolEffectKinds.Read,
            descriptors.Single(descriptor => descriptor.ToolKey == AiToolKeys.Business(AiToolCatalog.SearchUsersToolName))
                .EffectKind);
        Assert.Equal(AiToolEffectKinds.Proposal,
            AiToolDescriptors.Business(AiToolCatalog.ProposeDocumentToolName, "描述", writesData: true).EffectKind);
        Assert.Equal(AiToolEffectKinds.Code,
            AiToolDescriptors.Sandbox(AiToolCatalog.ExecuteCodeToolName, "描述").EffectKind);
        Assert.Equal(AiToolEffectKinds.Network,
            AiToolDescriptors.Information(AiToolCatalog.WebSearchToolName, "描述").EffectKind);
    }

    [Fact]
    public async Task E2_工作流只读工具按业务键登记且需授权不可写()
    {
        var facade = Substitute.For<IWorkflowAiToolFacade>();
        var catalog = BuildCatalog(granted: [],
            workflowToolService: BuildWorkflowService(facade));

        var tools = await catalog.ListAsync();

        var expected = new (string Name, string DisplayName)[]
        {
            (AiToolCatalog.DiscoverStartableProcessesToolName, "可发起流程"),
            (AiToolCatalog.GetProcessFormFieldsToolName, "流程表单字段"),
            (AiToolCatalog.QueryPendingTasksToolName, "待办查询"),
            (AiToolCatalog.QueryTaskDetailToolName, "待办详情"),
            (AiToolCatalog.QueryProcessProgressToolName, "流程进度"),
        };
        foreach (var (name, displayName) in expected)
        {
            var tool = tools.Single(item => item.Name == name);
            Assert.Equal(AiToolKeys.Business(name), tool.ToolKey);
            Assert.True(tool.RequiresGrant);
            Assert.False(tool.WritesData);
            Assert.Equal(displayName, tool.DisplayName);
        }
    }

    [Fact]
    public async Task E2_发起流程提案按业务键登记且为写工具()
    {
        var catalog = BuildCatalog(granted: [], workflowToolService: BuildProposalService());

        var tool = (await catalog.ListAsync()).Single(item => item.Name == AiToolCatalog.StartProcessProposalToolName);

        Assert.Equal(AiToolKeys.Business(AiToolCatalog.StartProcessProposalToolName), tool.ToolKey);
        Assert.True(tool.RequiresGrant);
        Assert.True(tool.WritesData);
        Assert.Equal("发起流程提案", tool.DisplayName);
    }

    [Fact]
    public async Task E2_审批提案按业务键登记且为写工具()
    {
        var catalog = BuildCatalog(granted: [],
            workflowToolService: BuildProposalService(canComplete: true));

        var tool = (await catalog.ListAsync()).Single(item => item.Name == AiToolCatalog.CompleteTaskProposalToolName);

        Assert.Equal(AiToolKeys.Business(AiToolCatalog.CompleteTaskProposalToolName), tool.ToolKey);
        Assert.True(tool.RequiresGrant);
        Assert.True(tool.WritesData);
        Assert.Equal("待办审批提案", tool.DisplayName);
    }

    [Fact]
    public async Task E2_ask模式剔除发起与审批写工具()
    {
        var catalog = BuildCatalog(granted: [],
            workflowToolService: BuildProposalService(canComplete: true));

        var functions = await VisibleFunctionsAsync(catalog, isSuperAdmin: true, [], excludeWriteTools: true);

        Assert.DoesNotContain(functions, function => function.Name == AiToolCatalog.StartProcessProposalToolName);
        Assert.DoesNotContain(functions, function => function.Name == AiToolCatalog.CompleteTaskProposalToolName);
    }

    [Fact]
    public async Task E2_无发起权限时不登记提案工具()
    {
        var catalog = BuildCatalog(granted: [],
            workflowToolService: BuildProposalService(granted: false));

        var names = await VisibleNamesAsync(catalog, isSuperAdmin: true, []);

        Assert.DoesNotContain(AiToolCatalog.StartProcessProposalToolName, names);
        Assert.DoesNotContain(AiToolCatalog.CompleteTaskProposalToolName, names);
    }

    [Fact]
    public async Task E2_无待办查看权限时不登记审批提案()
    {
        var catalog = BuildCatalog(granted: [], workflowToolService: BuildProposalService());

        var names = await VisibleNamesAsync(catalog, isSuperAdmin: true, []);

        Assert.Contains(AiToolCatalog.StartProcessProposalToolName, names);
        Assert.DoesNotContain(AiToolCatalog.CompleteTaskProposalToolName, names);
    }

    /// <summary>自动运行白名单为 null（交互模式）：写工具行为完全不变。</summary>
    [Fact]
    public async Task 自动运行白名单为null时交互模式行为不变()
    {
        var catalog = BuildCatalog(granted: [],
            builtinFunctions: [BuiltinCurrentUser(), BuiltinSaveMemory()],
            workflowToolService: BuildProposalService(canComplete: true));

        var names = (await VisibleFunctionsAsync(catalog, isSuperAdmin: true, [],
            autoExecutableWriteTools: null)).Select(static function => function.Name);

        Assert.Contains(AiToolCatalog.StartProcessProposalToolName, names);
        Assert.Contains(AiToolCatalog.SaveMemoryToolName, names);
    }

    /// <summary>自动运行白名单为空集合：写工具全剔，只读工具保留。</summary>
    [Fact]
    public async Task 自动运行白名单为空集合应剔除全部写工具()
    {
        var catalog = BuildCatalog(granted: [],
            builtinFunctions: [BuiltinCurrentUser(), BuiltinSaveMemory()],
            workflowToolService: BuildProposalService(canComplete: true));

        var names = (await VisibleFunctionsAsync(catalog, isSuperAdmin: true, [],
            autoExecutableWriteTools: new HashSet<string>(StringComparer.Ordinal)))
            .Select(static function => function.Name).ToArray();

        Assert.DoesNotContain(AiToolCatalog.StartProcessProposalToolName, names);
        Assert.DoesNotContain(AiToolCatalog.CompleteTaskProposalToolName, names);
        Assert.DoesNotContain(AiToolCatalog.SaveMemoryToolName, names);
        Assert.Contains("get_current_user", names);
        Assert.Contains(AiToolCatalog.QueryPendingTasksToolName, names);
    }

    /// <summary>命中白名单的写工具保留；记忆写入类即使被声明也恒剔（无人值守不得改写长期记忆）。</summary>
    [Fact]
    public async Task 自动运行白名单命中应保留且记忆写入恒剔()
    {
        var catalog = BuildCatalog(granted: [],
            builtinFunctions: [BuiltinCurrentUser(), BuiltinSaveMemory()],
            workflowToolService: BuildProposalService());

        // 白名单是精确工具键：业务工具为 business:{name}，内置记忆工具为 builtin:{name}
        var names = (await VisibleFunctionsAsync(catalog, isSuperAdmin: true, [],
            autoExecutableWriteTools: new HashSet<string>(StringComparer.Ordinal)
            {
                AiToolKeys.Business(AiToolCatalog.StartProcessProposalToolName),
                AiToolKeys.Builtin(AiToolCatalog.SaveMemoryToolName)
            })).Select(static function => function.Name).ToArray();

        Assert.Contains(AiToolCatalog.StartProcessProposalToolName, names);
        Assert.DoesNotContain(AiToolCatalog.SaveMemoryToolName, names);
        Assert.Contains("get_current_user", names);
    }

    /// <summary>白名单必须按精确工具键匹配：只写裸工具名不算命中，不得因此放行写工具。</summary>
    [Fact]
    public async Task 自动运行白名单按工具键而非工具名判定()
    {
        var catalog = BuildCatalog(granted: [],
            builtinFunctions: [BuiltinCurrentUser(), BuiltinSaveMemory()],
            workflowToolService: BuildProposalService());

        var names = (await VisibleFunctionsAsync(catalog, isSuperAdmin: true, [],
            autoExecutableWriteTools: new HashSet<string>(StringComparer.Ordinal)
            {
                AiToolCatalog.StartProcessProposalToolName
            })).Select(static function => function.Name).ToArray();

        Assert.DoesNotContain(AiToolCatalog.StartProcessProposalToolName, names);
    }

    [Fact]
    public async Task E2_未装配工作流模块时不登记工作流工具()
    {
        var catalog = BuildCatalog(granted: []);

        var names = await VisibleNamesAsync(catalog, isSuperAdmin: true, []);

        Assert.DoesNotContain(AiToolCatalog.DiscoverStartableProcessesToolName, names);
        Assert.DoesNotContain(AiToolCatalog.QueryTaskDetailToolName, names);
    }

    [Fact]
    public async Task E1_保存内置工具授权应被拒绝()
    {
        var handler = new SaveAiToolGrantCommandHandler(
            BuildCatalog(granted: []), new StubToolGrantProvider([]), StubDirectory());

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new SaveAiToolGrantCommand(AiToolKeys.Builtin("get_current_user"), [RoleId]),
                CancellationToken.None));

        Assert.Contains("无需授权", ex.Message);
    }

    [Fact]
    public async Task E1_保存不存在的工具应被拒绝()
    {
        var handler = new SaveAiToolGrantCommandHandler(
            BuildCatalog(granted: []), new StubToolGrantProvider([]), StubDirectory());

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new SaveAiToolGrantCommand(AiToolKeys.Business("not_exists_tool"), [RoleId]),
                CancellationToken.None));

        Assert.Contains("不存在", ex.Message);
    }

    [Fact]
    public async Task E1_保存授权应去重并覆盖式落库()
    {
        var provider = new StubToolGrantProvider([]);
        var handler = new SaveAiToolGrantCommandHandler(BuildCatalog(granted: []), provider, StubDirectory());
        var toolKey = AiToolKeys.Business(AiToolCatalog.SearchUsersToolName);

        var result = await handler.Handle(
            new SaveAiToolGrantCommand(toolKey, [RoleId, RoleId, -1]),
            CancellationToken.None);

        Assert.True(result);
        var saved = Assert.Single(provider.Saved);
        Assert.Equal(toolKey, saved.ToolKey);
        Assert.Equal(new long[] { RoleId }, saved.RoleIds);
    }

    [Fact]
    public async Task E1_保存含停用或不存在角色应被拒绝且不落库()
    {
        var provider = new StubToolGrantProvider([]);
        var handler = new SaveAiToolGrantCommandHandler(
            BuildCatalog(granted: []), provider, StubDirectory([RoleId]));
        var toolKey = AiToolKeys.Business(AiToolCatalog.SearchUsersToolName);

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new SaveAiToolGrantCommand(toolKey, [RoleId, OtherRoleId]),
                CancellationToken.None));

        Assert.Contains("停用", ex.Message);
        Assert.Empty(provider.Saved);
    }

    [Fact]
    public async Task E1_保存MCP授权应按ToolKey定位服务()
    {
        var provider = new StubToolGrantProvider([]);
        var handler = new SaveAiToolGrantCommandHandler(
            BuildCatalog(granted: [], mcpTools: BuildMcpTools()), provider, StubDirectory());
        var toolKey = AiToolKeys.Mcp("1002", McpToolName);

        var result = await handler.Handle(new SaveAiToolGrantCommand(toolKey, [OtherRoleId]),
            CancellationToken.None);

        Assert.True(result);
        var saved = Assert.Single(provider.Saved);
        Assert.Equal(toolKey, saved.ToolKey);
        Assert.Equal(new long[] { OtherRoleId }, saved.RoleIds);
    }

    [Fact]
    public async Task E3_子智能体按agent_id挂载且需授权并不进MCP目录()
    {
        const long subAgentId = 77;
        var subAgent = BuildSubAgent(subAgentId);
        var invoker = Substitute.For<IAiSubAgentInvoker>();
        invoker.InvokeAsync(Arg.Any<AiPublishedAgent>(), "输入", $"session-1_agent_{subAgentId}",
                Arg.Any<AiSubAgentCallContext>(), Arg.Any<CancellationToken>())
            .Returns(new AiSubAgentResult("子智能体回复", 12, 3));
        var context = new AiSubAgentCallContext(9, 1, "session-1", 8);

        // 非超管未授权：与业务/MCP 同口径默认拒绝
        var denied = await VisibleFunctionsAsync(BuildCatalog(granted: []), false, [RoleId],
            subAgents: [subAgent], subContext: context, subAgentInvoker: invoker);
        Assert.DoesNotContain(denied, function => function.Name == AiToolCatalog.AgentToolName(subAgentId));

        var catalog = BuildCatalog(granted: [AiToolKeys.Agent(subAgentId)]);
        var functions = await VisibleFunctionsAsync(catalog, false, [RoleId],
            subAgents: [subAgent], subContext: context, subAgentInvoker: invoker);
        var agentFunction = Assert.Single(functions, function => function.Name == AiToolCatalog.AgentToolName(subAgentId));
        Assert.Contains(subAgent.Name, agentFunction.Description, StringComparison.Ordinal);

        var invoked = await agentFunction.InvokeAsync(
            new AIFunctionArguments(new Dictionary<string, object?> { ["input"] = "输入" }),
            CancellationToken.None);
        var text = invoked switch
        {
            string value => value,
            JsonElement element => element.GetString(),
            _ => invoked?.ToString()
        };
        Assert.Equal("子智能体回复", text);

        // /mcp 暴露面只含 IEnumerable<AIFunction>：子智能体工具不进 MCP；
        // 目录（授权页）只有注入 IAiAgentRuntimeReader 后才出现子智能体——本用例未注入，因此仍为空
        Assert.DoesNotContain(await catalog.ListAsync(), tool => tool.Source == "子智能体");
        Assert.DoesNotContain(await catalog.ListAsync(), tool => tool.ToolKey == AiToolKeys.Agent(subAgentId));
    }

    /// <summary>授权页目录必须能看到已发布子智能体，否则无法给角色授权。</summary>
    [Fact]
    public async Task E3_授权页目录包含已发布子智能体工具()
    {
        var reader = Substitute.For<IAiAgentRuntimeReader>();
        reader.ListPublishedAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>()).Returns([BuildSubAgent(77)]);
        var catalog = BuildCatalog(granted: [], agentRuntimeReader: reader);

        var listed = await catalog.ListAsync();

        var descriptor = Assert.Single(listed, tool => tool.Source == "子智能体");
        Assert.Equal(AiToolCatalog.AgentToolName(77), descriptor.Name);
        Assert.Equal(AiToolKeys.Agent(77), descriptor.ToolKey);
        Assert.True(descriptor.RequiresGrant);
    }

    [Fact]
    public async Task E3_子智能体工具键稳定且描述包含名称与摘要()
    {
        var catalog = BuildCatalog(granted: [AiToolKeys.Agent(77)]);

        var tools = await VisibleFunctionsAsync(catalog, true, [],
            subAgents: [BuildSubAgent(77)], subContext: new AiSubAgentCallContext(9, 1, "s", 8),
            subAgentInvoker: Substitute.For<IAiSubAgentInvoker>());

        var function = Assert.Single(tools, tool => tool.Name == AiToolCatalog.AgentToolName(77));
        Assert.StartsWith("调用子智能体「数据分析师」", function.Description, StringComparison.Ordinal);
        Assert.Contains("负责取数与报表", function.Description, StringComparison.Ordinal);
    }

    /// <summary>：技能注册为 skill_{name} 工具，需授权且不进 MCP 暴露面。</summary>
    [Fact]
    public async Task E5_声明的技能按当前启用版本挂载且调用返回防注入边界内容()
    {
        var package = BuildSkill(501, "data-report", "数据报表技能", "第一行摘要\n第二行", "正文内容");
        var catalog = BuildCatalog(granted: [AiToolKeys.Skill("data-report")],
            skillCatalog: new StubSkillCatalog([new SkillRow(package, true)]));

        var tools = await VisibleFunctionsAsync(catalog, false, [RoleId], new AiAgentSkillsConfig(
            ToolNames: ["get_current_user", "get_server_time"],
            SkillVersionIds: [501]));
        var function = Assert.Single(tools, tool => tool.Name == "skill_data-report");
        Assert.Contains("数据报表技能", function.Description, StringComparison.Ordinal);

        var result = await function.InvokeAsync(
            new AIFunctionArguments(new Dictionary<string, object?>()), CancellationToken.None);
        var text = result switch
        {
            string value => value,
            JsonElement element => element.GetString(),
            _ => result?.ToString()
        };
        Assert.NotNull(text);
        Assert.StartsWith(AiSkillToolBuilder.StartMarkerPrefix, text, StringComparison.Ordinal);
        Assert.True(AiSkillToolBuilder.TryReadBoundaries(text, out var endMarker));
        Assert.EndsWith(endMarker + Environment.NewLine, text, StringComparison.Ordinal);
        Assert.Equal(NonceOf(text, start: true), NonceOf(endMarker, start: false));
        Assert.Contains("附带资源（只读引用，需要时请按路径说明去读取，不要臆造内容）", text, StringComparison.Ordinal);
        Assert.Contains("第一行摘要", text, StringComparison.Ordinal);
        // 资源只注入路径与摘要，不注入全文
        Assert.DoesNotContain("RESOURCE_SECRET_BODY", text, StringComparison.Ordinal);

        // 未声明 / 未授权 / 非超管：均不可见
        var other = await VisibleFunctionsAsync(
            BuildCatalog(granted: [], skillCatalog: new StubSkillCatalog([new SkillRow(package, true)])),
            false, [RoleId], new AiAgentSkillsConfig(
                ToolNames: ["get_current_user", "get_server_time"], SkillVersionIds: [501]));
        Assert.DoesNotContain(other, tool => tool.Name == "skill_data-report");
        var notDeclared = await VisibleFunctionsAsync(
            BuildCatalog(granted: [AiToolKeys.Skill("data-report")],
                skillCatalog: new StubSkillCatalog([new SkillRow(package, true)])),
            false, [RoleId], new AiAgentSkillsConfig());
        Assert.DoesNotContain(notDeclared, tool => tool.Name == "skill_data-report");

        // 目录（授权页清单）必须含技能工具：否则 agent_* / skill_* 永远无法被角色授权，运行期必然默认拒绝；
        // 但 /mcp 暴露面仍不含业务/子智能体/技能工具
        var listed = await catalog.ListAsync();
        Assert.Contains(listed, tool => tool.Source == "技能" && tool.Name == "skill_data-report");
    }

    /// <summary>热插拔：停用的技能在运行期立即消失。</summary>
    [Fact]
    public async Task E5_停用技能后工具不再出现()
    {
        var enabled = new SkillRow(BuildSkill(502, "hot-plug", "热插拔技能", null, "正文"), true);
        var disabled = enabled with { Enabled = false };

        var on = await VisibleFunctionsAsync(
            BuildCatalog(granted: [AiToolKeys.Skill("hot-plug")],
                skillCatalog: new StubSkillCatalog([enabled])),
            true, [], new AiAgentSkillsConfig(
                ToolNames: ["get_current_user", "get_server_time"], SkillVersionIds: [502]));
        Assert.Contains(on, tool => tool.Name == "skill_hot-plug");

        var off = await VisibleFunctionsAsync(
            BuildCatalog(granted: [AiToolKeys.Skill("hot-plug")],
                skillCatalog: new StubSkillCatalog([disabled])),
            true, [], new AiAgentSkillsConfig(
                ToolNames: ["get_current_user", "get_server_time"], SkillVersionIds: [502]));
        Assert.DoesNotContain(off, tool => tool.Name == "skill_hot-plug");
    }

    /// <summary>单轮工具数护栏：超出 MaxToolsPerTurn 时按 内置 → 业务 → 子智能体 → 技能 → MCP 裁剪。</summary>
    [Fact]
    public async Task E5_超出MaxToolsPerTurn时按固定优先级裁剪()
    {
        var options = new AiOptions();
        options.Tools.MaxToolsPerTurn = 2;

        var catalog = BuildCatalog(granted: [], options: options,
            skillCatalog: new StubSkillCatalog([new SkillRow(
                BuildSkill(503, "budget-skill", "预算技能", null, "正文"), true)]));

        var functions = await VisibleFunctionsAsync(catalog, true, [], new AiAgentSkillsConfig(
            ToolNames: ["get_current_user", "get_server_time"], SkillVersionIds: [503]));
        Assert.Equal(2, functions.Count);
        Assert.Equal(["get_current_user", "get_server_time"], functions.Select(function => function.Name).ToArray());
    }

    /// <summary>
    /// 授权过滤必须先于工具数预算：未授权工具不得占满名额，把已授权工具挤出本轮
    /// （否则角色已授予的调度工具会因目录中未授权项过多而静默消失）。
    /// </summary>
    [Fact]
    public async Task E5_授权过滤必须先于预算裁剪()
    {
        var options = new AiOptions();
        options.Tools.MaxToolsPerTurn = 3;

        // 只授权字典工具；部门树/用户搜索保持未授权，数量上足以占满预算名额
        var grantedKey = AiToolKeys.Business(AiToolCatalog.DictItemsToolName);
        var catalog = BuildCatalog(granted: [grantedKey], options: options);

        var functions = await VisibleFunctionsAsync(catalog, isSuperAdmin: false, [RoleId]);

        Assert.Equal(3, functions.Count);
        Assert.Contains(functions, tool => tool.Name == AiToolCatalog.DictItemsToolName);
        Assert.DoesNotContain(functions, tool => tool.Name == AiToolCatalog.DepartmentTreeToolName);
        Assert.DoesNotContain(functions, tool => tool.Name == AiToolCatalog.SearchUsersToolName);
    }

    /// <summary>注入内容超预算时按「整体」截断：标记 / 元信息 / 清单 / 正文共享同一上限。</summary>
    [Fact]
    public void E5_技能注入超预算时整体截断并标注()
    {
        var package = new AiPublishedSkill(504, 504, "long-skill", 1, "长技能", new string('字', 2_000),
            [new AiSkillResourceEntry("assets/example.md", 10, "资源摘要")]);

        var content = AiSkillToolBuilder.BuildContent(package, 300);

        Assert.True(content.Length <= 300, $"注入长度 {content.Length} 超过上限 300");
        Assert.Contains("技能内容已按单工具注入上限 300 字符截断", content, StringComparison.Ordinal);
        Assert.StartsWith(AiSkillToolBuilder.StartMarkerPrefix, content, StringComparison.Ordinal);
        Assert.True(AiSkillToolBuilder.TryReadBoundaries(content, out var contentEnd));
        Assert.EndsWith(contentEnd + Environment.NewLine, content, StringComparison.Ordinal);
        Assert.Equal(NonceOf(content, start: true), NonceOf(contentEnd, start: false));

        // 预算极端小时仍保留起止边界（防注入隔离不可省）
        var tiny = AiSkillToolBuilder.BuildContent(package, 8);
        Assert.StartsWith(AiSkillToolBuilder.StartMarkerPrefix, tiny, StringComparison.Ordinal);
        Assert.True(AiSkillToolBuilder.TryReadBoundaries(tiny, out var tinyEnd));
        Assert.EndsWith(tinyEnd + Environment.NewLine, tiny, StringComparison.Ordinal);
        Assert.Equal(NonceOf(tiny, start: true), NonceOf(tinyEnd, start: false));
    }

    /// <summary>从起始/结束边界中提取 nonce（用于断言起止 nonce 一致）。</summary>
    private static string NonceOf(string text, bool start)
    {
        var pattern = start
            ? "<<<技能指令开始:([A-Za-z0-9_-]+)>>>"
            : "<<<技能指令结束:([A-Za-z0-9_-]+)>>>";
        var match = System.Text.RegularExpressions.Regex.Match(text, pattern);
        Assert.True(match.Success, $"未找到{(start ? "起始" : "结束")}边界：{text}");
        return match.Groups[1].Value;
    }

    private static async Task<List<string>> VisibleNamesAsync(AiToolCatalog catalog, bool isSuperAdmin,
        long[] roleIds, AiAgentSkillsConfig? skills = null, bool excludeWriteTools = false)
    {
        var tools = await catalog.ListVisibleAsync(new AiTurnToolsetRequest(isSuperAdmin, roleIds, skills,
            excludeWriteTools, SkillRefs: null, SubAgents: [], SubContext: null, SubAgentInvoker: null,
            TurnScope: null));
        return [.. tools.Select(tool => tool.Name)];
    }

    private static async Task<List<AIFunction>> VisibleFunctionsAsync(AiToolCatalog catalog, bool isSuperAdmin,
        long[] roleIds, AiAgentSkillsConfig? skills = null, bool excludeWriteTools = false,
        IReadOnlyList<AiPublishedAgent>? subAgents = null, AiSubAgentCallContext? subContext = null,
        IAiSubAgentInvoker? subAgentInvoker = null, IReadOnlySet<string>? autoExecutableWriteTools = null)
    {
        var functions = await catalog.BuildTurnFunctionsAsync(new AiTurnToolsetRequest(isSuperAdmin, roleIds, skills,
            excludeWriteTools, SkillRefs: null, subAgents ?? [], subContext, subAgentInvoker, TurnScope: null,
            AutoExecutableWriteTools: autoExecutableWriteTools));
        return [.. functions];
    }

    private static AiPublishedAgent BuildSubAgent(long agentId) => new(
        agentId, agentId * 10, $"sub-{agentId}", "数据分析师", "负责取数与报表",
        1, "hash", new AiAgentSnapshot("single", "chat-main",
            new AiAgentPromptSnapshot("system.assistant", 1, "正文"),
            new AiAgentModelParameters(), new AiAgentKnowledgeConfig(),
            new AiAgentSkillsConfig(), new AiAgentOrchestrationConfig(), new AiAgentBasicConfig()),
        []);

    [Fact]
    public async Task 编排工具候选剔除MCP与技能子智能体且不受单轮预算截断()
    {
        var options = new AiOptions();
        options.Tools.MaxToolsPerTurn = 1;
        var catalog = BuildCatalog(granted: [], mcpTools: BuildMcpTools(), options: options);
        var user = Substitute.For<ICurrentUser>();
        user.IsAdmin.Returns(true);
        var handler = new GetAiToolOptionsQueryHandler(catalog, user);

        var result = await handler.Handle(new GetAiToolOptionsQuery(), CancellationToken.None);

        Assert.True(result.Items.Count > 1, "候选接口必须关闭单轮工具数预算截断");
        Assert.Contains(result.Items, item => item.Name == "get_current_user");
        Assert.DoesNotContain(result.Items, item => item.Source == "MCP");
        Assert.DoesNotContain(result.Items, item => item.Name == McpToolName);
    }

    [Fact]
    public async Task 编排工具候选对非超管按角色授权过滤()
    {
        var catalog = BuildCatalog(granted: [], mcpTools: BuildMcpTools());
        var user = Substitute.For<ICurrentUser>();
        user.IsAdmin.Returns(false);
        var handler = new GetAiToolOptionsQueryHandler(catalog, user);

        var result = await handler.Handle(new GetAiToolOptionsQuery(), CancellationToken.None);

        Assert.Contains(result.Items, item => item.Name == "get_current_user");
        Assert.All(result.Items, item => Assert.False(item.RequiresGrant));
    }

    private static ISystemDirectory StubDirectory(IReadOnlyCollection<long>? enabledRoleIds = null,
        Dictionary<long, string>? roleNames = null)
    {
        var directory = Substitute.For<ISystemDirectory>();
        directory.GetEnabledRoleIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<long>>(
                enabledRoleIds is null
                    ? call.Arg<IReadOnlyCollection<long>>().Distinct().ToArray()
                    : call.Arg<IReadOnlyCollection<long>>().Where(enabledRoleIds.Contains).Distinct().ToArray()));
        directory.GetRoleNamesAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyDictionary<long, string>>(
                call.Arg<IReadOnlyCollection<long>>()
                    .Distinct()
                    .Where(id => roleNames is null || roleNames.ContainsKey(id))
                    .ToDictionary(id => id, id => roleNames is null ? $"角色{id}" : roleNames[id])));
        return directory;
    }

    private static AiToolCatalog BuildCatalog(IReadOnlyList<string> granted,
        IReadOnlyList<AiMcpServerTools>? mcpTools = null,
        IReadOnlyList<AIFunction>? builtinFunctions = null,
        StubToolGrantProvider? grantProvider = null,
        WorkflowAiToolService? workflowToolService = null,
        StubSkillCatalog? skillCatalog = null,
        IAiAgentRuntimeReader? agentRuntimeReader = null,
        AiOptions? options = null)
    {
        var sources = new List<IAiToolSource>
        {
            new BuiltinToolSource(builtinFunctions ?? [BuiltinCurrentUser(), BuiltinServerTime()]),
            new BusinessToolSource(new StubBusinessToolService()),
        };
        if (workflowToolService is not null)
        {
            sources.Add(new WorkflowToolSource([workflowToolService]));
        }

        var reader = agentRuntimeReader ?? Substitute.For<IAiAgentRuntimeReader>();
        if (agentRuntimeReader is null)
        {
            reader.ListPublishedAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>())
                .Returns(Array.Empty<AiPublishedAgent>());
        }
        var clientDomain = Substitute.For<ICurrentClientDomain>();
        clientDomain.GetDomainAsync(Arg.Any<CancellationToken>()).Returns((string?)null);
        sources.Add(new SubAgentToolSource(reader, clientDomain));
        if (skillCatalog is not null)
        {
            sources.Add(new SkillToolSource([skillCatalog], [], AiToolTestBootstrap.OptionsMonitor(options),
                AiToolTestBootstrap.NullLog<SkillToolSource>()));
        }

        sources.Add(new McpToolSource(new StubMcpClientToolSource(mcpTools)));

        return new AiToolCatalog(sources, grantProvider ?? new StubToolGrantProvider(granted),
            AiToolTestBootstrap.OptionsMonitor(options), AiToolTestBootstrap.NullLog<AiToolCatalog>());
    }

    private static WorkflowAiToolService BuildWorkflowService(IWorkflowAiToolFacade facade)
        => new([facade], [], Substitute.For<ICurrentUser>(), TimeProvider.System, Options.Create(new AiOptions()));

    private static WorkflowAiToolService BuildProposalService(bool granted = true, bool canComplete = false)
    {
        var store = Substitute.For<IAiToolActionStore>();
        store.CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>()).Returns(9001L);
        var permissions = new List<string>();
        if (granted)
        {
            permissions.Add(WorkflowPermissionCodes.TaskStart);
        }
        if (canComplete)
        {
            permissions.Add(WorkflowPermissionCodes.TaskList);
        }
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.LoginUser.Returns(new LoginUser
        {
            UserId = 1,
            Username = "tester",
            Nickname = "测试用户",
            MenuPermission = new HashSet<string>(permissions)
        });
        return new WorkflowAiToolService([Substitute.For<IWorkflowAiToolFacade>()], [store], currentUser,
            TimeProvider.System, Options.Create(new AiOptions()));
    }

    private static IReadOnlyList<AiMcpServerTools> BuildMcpTools() =>
    [
        new AiMcpServerTools("1001", "服务甲", [McpFunction("服务甲")]),
        new AiMcpServerTools("1002", "服务乙", [McpFunction("服务乙")]),
    ];

    private static AIFunction BuiltinCurrentUser()
        => AIFunctionFactory.Create((Func<string>)GetCurrentUser, "get_current_user", "当前登录用户");

    private static AIFunction BuiltinServerTime()
        => AIFunctionFactory.Create((Func<string>)GetServerTime, "get_server_time", "服务端时间");

    private static AIFunction BuiltinSaveMemory()
        => AIFunctionFactory.Create((Func<string>)(() => "{}"), AiToolCatalog.SaveMemoryToolName, "保存记忆");

    private static AIFunction McpFunction(string description)
        => AIFunctionFactory.Create((Func<string>)(() => description), McpToolName, description);

    private static string GetCurrentUser() => "{}";

    private static string GetServerTime() => "{}";

    private static AiPublishedSkill BuildSkill(long id, string name, string description,
        string? resourceSummary, string resourceBody)
    {
        var resources = new List<AiSkillResourceEntry>
        {
            new("assets/example.md", resourceBody.Length, resourceSummary ?? "资源摘要")
        };
        return new AiPublishedSkill(id, id, name, 1, description,
            $"---\nname: {name}\ndescription: x\n---\n技能正文", resources);
    }

    /// <summary>测试用：把发布快照与启用标记绑定，模拟目录查询对停用记录的过滤。</summary>
    private sealed record SkillRow(AiPublishedSkill Package, bool Enabled);

    private sealed class StubSkillCatalog(IReadOnlyList<SkillRow> packages)
        : IAiSkillCatalog
    {
        public Task<IReadOnlyList<AiPublishedSkill>> ListEnabledAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AiPublishedSkill>>(packages.Where(row => row.Enabled).Select(row => row.Package).ToList());

        public Task<IReadOnlyList<AiPublishedSkill>> ListEnabledByIdsAsync(
            IReadOnlyCollection<long> ids, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AiPublishedSkill>>(packages.Where(row => row.Enabled && ids.Contains(row.Package.Id))
                .Select(row => row.Package).ToList());

        public Task InvalidateAsync(CancellationToken ct = default) => Task.CompletedTask;
    }
}
