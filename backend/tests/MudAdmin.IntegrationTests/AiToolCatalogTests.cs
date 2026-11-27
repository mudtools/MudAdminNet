using Microsoft.Extensions.AI;

using MudAdmin.Api.Ai;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Ai;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.IntegrationTests;

/// <summary>
/// AI 工具治理测试（docs/ai-assistant-remediation-plan.md ADR-13 / E-2）：
/// 默认拒绝、角色白名单命中、超管旁路、内置工具豁免，以及覆盖式保存命令的校验。
/// 全部离线：工具函数用桩 AIFunction，授权读取用内存实现。
/// </summary>
public class AiToolCatalogTests
{
    private const long RoleId = 100;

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
        var catalog = BuildCatalog(granted: [AiToolCatalog.SearchUsersToolName]);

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
    public async Task E2_内置工具与业务工具在清单中标记是否需授权()
    {
        var catalog = BuildCatalog(granted: []);

        var tools = await catalog.ListAsync();

        Assert.False(tools.Single(tool => tool.Name == "get_current_user").RequiresGrant);
        Assert.True(tools.Single(tool => tool.Name == AiToolCatalog.DepartmentTreeToolName).RequiresGrant);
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
    public async Task E1_保存内置工具授权应被拒绝()
    {
        var handler = new SaveAiToolGrantCommandHandler(BuildCatalog(granted: []), new StubGrantProvider([]));

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new SaveAiToolGrantCommand("get_current_user", [RoleId]), CancellationToken.None));

        Assert.Contains("无需授权", ex.Message);
    }

    [Fact]
    public async Task E1_保存不存在的工具应被拒绝()
    {
        var handler = new SaveAiToolGrantCommandHandler(BuildCatalog(granted: []), new StubGrantProvider([]));

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new SaveAiToolGrantCommand("not_exists_tool", [RoleId]), CancellationToken.None));

        Assert.Contains("不存在", ex.Message);
    }

    [Fact]
    public async Task E1_保存授权应去重并覆盖式落库()
    {
        var provider = new StubGrantProvider([]);
        var handler = new SaveAiToolGrantCommandHandler(BuildCatalog(granted: []), provider);

        var result = await handler.Handle(
            new SaveAiToolGrantCommand(AiToolCatalog.SearchUsersToolName, [RoleId, RoleId, -1]),
            CancellationToken.None);

        Assert.True(result);
        var saved = Assert.Single(provider.Saved);
        Assert.Equal(AiToolCatalog.SearchUsersToolName, saved.ToolName);
        Assert.Equal(new long[] { RoleId }, saved.RoleIds);
    }

    private static AiToolCatalog BuildCatalog(IReadOnlyList<string> granted)
        => new([BuiltinCurrentUser(), BuiltinServerTime()], new StubMcpToolSource(), new StubBusinessTools(),
            new StubGrantProvider(granted));

    private static AIFunction BuiltinCurrentUser()
        => AIFunctionFactory.Create((Func<string>)GetCurrentUser, "get_current_user", "当前登录用户");

    private static AIFunction BuiltinServerTime()
        => AIFunctionFactory.Create((Func<string>)GetServerTime, "get_server_time", "服务端时间");

    private static string GetCurrentUser() => "{}";

    private static string GetServerTime() => "{}";

    private sealed class StubMcpToolSource : IMcpClientToolSource
    {
        public ValueTask<IReadOnlyList<AIFunction>> GetToolsAsync(CancellationToken ct = default)
            => ValueTask.FromResult<IReadOnlyList<AIFunction>>([]);

        public ValueTask<IReadOnlyList<AiMcpServerTools>> GetToolsByServerAsync(CancellationToken ct = default)
            => ValueTask.FromResult<IReadOnlyList<AiMcpServerTools>>([]);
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

    private sealed class StubGrantProvider(IReadOnlyList<string> granted) : IAiToolGrantProvider
    {
        public List<(string ToolName, IReadOnlyList<long> RoleIds)> Saved { get; } = [];

        public Task<IReadOnlySet<string>> GetGrantedToolNamesAsync(IReadOnlyCollection<long> roleIds,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlySet<string>>(granted.ToHashSet(StringComparer.Ordinal));

        public Task<IReadOnlyList<AiToolGrantEntry>> ListAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AiToolGrantEntry>>([]);

        public Task ReplaceAsync(string toolName, IReadOnlyCollection<long> roleIds,
            CancellationToken ct = default)
        {
            Saved.Add((toolName, roleIds.ToList()));
            return Task.CompletedTask;
        }
    }
}
