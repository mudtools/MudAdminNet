using System.Text.Json;

using Microsoft.Extensions.AI;

using NSubstitute;

using MudAdmin.Api.Ai;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Ai;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.IntegrationTests;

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

        var names = await catalog.GetVisibleNamesAsync(isSuperAdmin: false, [RoleId]);

        Assert.Contains("get_current_user", names);
        Assert.DoesNotContain(AiToolCatalog.DepartmentTreeToolName, names);
        Assert.DoesNotContain(AiToolCatalog.SearchUsersToolName, names);
        Assert.DoesNotContain(AiToolCatalog.DictItemsToolName, names);
    }

    [Fact]
    public async Task E2_角色白名单命中时业务工具可见()
    {
        var catalog = BuildCatalog(granted: [AiToolKeys.Business(AiToolCatalog.SearchUsersToolName)]);

        var names = await catalog.GetVisibleNamesAsync(isSuperAdmin: false, [RoleId]);

        Assert.Contains(AiToolCatalog.SearchUsersToolName, names);
        Assert.DoesNotContain(AiToolCatalog.DepartmentTreeToolName, names);
    }

    [Fact]
    public async Task E2_超管旁路可见全部业务工具()
    {
        var catalog = BuildCatalog(granted: []);

        var names = await catalog.GetVisibleNamesAsync(isSuperAdmin: true, []);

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
        var catalog = new AiToolCatalog([BuiltinCurrentUser(), BuiltinServerTime(), duplicate],
            new StubMcpToolSource(), new StubBusinessTools(), new StubGrantProvider([]));

        var names = await catalog.GetVisibleNamesAsync(isSuperAdmin: true, []);

        Assert.Equal(1, names.Count(name => name == "get_server_time"));
    }

    [Fact]
    public async Task E2_MCP工具默认拒绝且超管旁路()
    {
        var catalog = BuildCatalog(granted: [], BuildMcpTools());

        var tools = await catalog.ListAsync();
        var mcpTools = tools.Where(tool => tool.Source == "MCP").ToArray();
        Assert.Equal(2, mcpTools.Length);
        Assert.All(mcpTools, tool => Assert.True(tool.RequiresGrant));
        // 外部 MCP 工具未登记显示名：回退为工具名本身，管理端不出现空白
        Assert.All(mcpTools, tool => Assert.Equal(tool.Name, tool.DisplayName));
        Assert.Contains(mcpTools, tool => tool.ToolKey == AiToolKeys.Mcp("1001", McpToolName));
        Assert.Contains(mcpTools, tool => tool.ToolKey == AiToolKeys.Mcp("1002", McpToolName));

        var userNames = await catalog.GetVisibleNamesAsync(isSuperAdmin: false, [RoleId]);
        Assert.DoesNotContain(McpToolName, userNames);

        var adminNames = await catalog.GetVisibleNamesAsync(isSuperAdmin: true, []);
        Assert.Equal(2, adminNames.Count(name => name == McpToolName));
    }

    [Fact]
    public async Task E2_跨MCP服务同名工具授权互不影响()
    {
        var firstKey = AiToolKeys.Mcp("1001", McpToolName);
        var secondKey = AiToolKeys.Mcp("1002", McpToolName);

        var firstCatalog = BuildCatalog(granted: [firstKey], BuildMcpTools());
        var firstFunctions = await firstCatalog.GetVisibleFunctionsAsync(isSuperAdmin: false, [RoleId]);
        var firstVisible = Assert.Single(firstFunctions, function => function.Description == "服务甲");
        Assert.NotEqual(McpToolName, firstVisible.Name);

        var secondCatalog = BuildCatalog(granted: [secondKey], BuildMcpTools());
        var secondFunctions = await secondCatalog.GetVisibleFunctionsAsync(isSuperAdmin: false, [RoleId]);
        var secondVisible = Assert.Single(secondFunctions, function => function.Description == "服务乙");
        Assert.NotEqual(McpToolName, secondVisible.Name);
    }

    [Fact]
    public async Task E2_跨MCP服务同名工具必须使用不同运行期名称且保留原调度语义()
    {
        var catalog = BuildCatalog(granted: [AiToolKeys.Mcp("1001", McpToolName),
            AiToolKeys.Mcp("1002", McpToolName)], BuildMcpTools());

        var functions = (await catalog.GetVisibleFunctionsAsync(isSuperAdmin: false, [RoleId]))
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
        var provider = new StubGrantProvider([], [
            new AiToolGrantEntry(firstKey, RoleId),
            new AiToolGrantEntry(firstKey, RoleId),
            new AiToolGrantEntry(secondKey, OtherRoleId),
        ]);
        var catalog = BuildCatalog(granted: [], BuildMcpTools());
        var directory = Substitute.For<ISystemDirectory>();
        directory.ListRolesAsync(Arg.Any<string?>(), Arg.Any<string?>(), Arg.Any<int>(), Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns(new DirectoryPage(2, [
                new DirectoryItem(RoleId, "role-a", "角色甲", null, null),
                new DirectoryItem(OtherRoleId, "role-b", "角色乙", null, null),
            ]));
        var handler = new GetAiToolListQueryHandler(catalog, provider, directory);

        var result = await handler.Handle(new GetAiToolListQuery(), CancellationToken.None);

        var mcpItems = result.Items.Where(item => item.Source == "MCP").ToArray();
        Assert.Equal(2, mcpItems.Length);
        var firstItem = mcpItems.Single(item => item.ToolKey == firstKey);
        var secondItem = mcpItems.Single(item => item.ToolKey == secondKey);
        Assert.Equal(McpToolName, firstItem.Name);
        Assert.Equal(McpToolName, secondItem.Name);
        Assert.Equal(new long[] { RoleId }, firstItem.RoleIds);
        Assert.Equal(new long[] { OtherRoleId }, secondItem.RoleIds);

        // 管理端列表必须带显示名（工具名称列），并与工具目录同口径
        Assert.Equal("当前用户信息", result.Items.Single(item => item.Name == "get_current_user").DisplayName);
    }

    [Fact]
    public async Task E1_保存内置工具授权应被拒绝()
    {
        var handler = new SaveAiToolGrantCommandHandler(BuildCatalog(granted: []), new StubGrantProvider([]));

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new SaveAiToolGrantCommand(AiToolKeys.Builtin("get_current_user"), [RoleId]),
                CancellationToken.None));

        Assert.Contains("无需授权", ex.Message);
    }

    [Fact]
    public async Task E1_保存不存在的工具应被拒绝()
    {
        var handler = new SaveAiToolGrantCommandHandler(BuildCatalog(granted: []), new StubGrantProvider([]));

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new SaveAiToolGrantCommand(AiToolKeys.Business("not_exists_tool"), [RoleId]),
                CancellationToken.None));

        Assert.Contains("不存在", ex.Message);
    }

    [Fact]
    public async Task E1_保存授权应去重并覆盖式落库()
    {
        var provider = new StubGrantProvider([]);
        var handler = new SaveAiToolGrantCommandHandler(BuildCatalog(granted: []), provider);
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
    public async Task E1_保存MCP授权应按ToolKey定位服务()
    {
        var provider = new StubGrantProvider([]);
        var handler = new SaveAiToolGrantCommandHandler(BuildCatalog(granted: [], BuildMcpTools()), provider);
        var toolKey = AiToolKeys.Mcp("1002", McpToolName);

        var result = await handler.Handle(new SaveAiToolGrantCommand(toolKey, [OtherRoleId]),
            CancellationToken.None);

        Assert.True(result);
        var saved = Assert.Single(provider.Saved);
        Assert.Equal(toolKey, saved.ToolKey);
        Assert.Equal(new long[] { OtherRoleId }, saved.RoleIds);
    }

    private static AiToolCatalog BuildCatalog(IReadOnlyList<string> granted,
        IReadOnlyList<AiMcpServerTools>? mcpTools = null)
        => new([BuiltinCurrentUser(), BuiltinServerTime()], new StubMcpToolSource(mcpTools), new StubBusinessTools(),
            new StubGrantProvider(granted));

    private static IReadOnlyList<AiMcpServerTools> BuildMcpTools() =>
    [
        new AiMcpServerTools("1001", "服务甲", [McpFunction("服务甲")]),
        new AiMcpServerTools("1002", "服务乙", [McpFunction("服务乙")]),
    ];

    private static AIFunction BuiltinCurrentUser()
        => AIFunctionFactory.Create((Func<string>)GetCurrentUser, "get_current_user", "当前登录用户");

    private static AIFunction BuiltinServerTime()
        => AIFunctionFactory.Create((Func<string>)GetServerTime, "get_server_time", "服务端时间");

    private static AIFunction McpFunction(string description)
        => AIFunctionFactory.Create((Func<string>)(() => description), McpToolName, description);

    private static string GetCurrentUser() => "{}";

    private static string GetServerTime() => "{}";

    private sealed class StubMcpToolSource(IReadOnlyList<AiMcpServerTools>? groups = null) : IMcpClientToolSource
    {
        public ValueTask<IReadOnlyList<AIFunction>> GetToolsAsync(CancellationToken ct = default)
            => ValueTask.FromResult<IReadOnlyList<AIFunction>>(groups?.SelectMany(group => group.Tools).ToArray() ?? []);

        public ValueTask<IReadOnlyList<AiMcpServerTools>> GetToolsByServerAsync(CancellationToken ct = default)
            => ValueTask.FromResult<IReadOnlyList<AiMcpServerTools>>(groups ?? []);
    }

    private sealed class StubBusinessTools : IAiBusinessToolService
    {
        public Task<string> GetDepartmentTreeJsonAsync(CancellationToken ct = default)
            => Task.FromResult("{}");

        public Task<string> SearchUsersJsonAsync(string? keyword, int limit = 5, CancellationToken ct = default)
            => Task.FromResult("{}");

        public Task<string> GetDictItemsJsonAsync(string dictType, CancellationToken ct = default)
            => Task.FromResult("{}");
    }

    private sealed class StubGrantProvider(IReadOnlyList<string> granted,
        IReadOnlyList<AiToolGrantEntry>? entries = null) : IAiToolGrantProvider
    {
        public List<(string ToolKey, IReadOnlyList<long> RoleIds)> Saved { get; } = [];

        public Task<IReadOnlySet<string>> GetGrantedToolKeysAsync(IReadOnlyCollection<long> roleIds,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlySet<string>>(granted.ToHashSet(StringComparer.Ordinal));

        public Task<IReadOnlyList<AiToolGrantEntry>> ListAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AiToolGrantEntry>>(entries ?? []);

        public Task ReplaceAsync(string toolKey, IReadOnlyCollection<long> roleIds,
            CancellationToken ct = default)
        {
            Saved.Add((toolKey, roleIds.ToList()));
            return Task.CompletedTask;
        }
    }
}
