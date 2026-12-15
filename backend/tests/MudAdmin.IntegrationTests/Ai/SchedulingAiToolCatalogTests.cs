using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Contracts.Monitoring;
using MudAdmin.Api.Contracts.Scheduling;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.Ai;
using MudAdmin.Ai.Scheduling;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.IntegrationTests.Ai;

/// <summary>
/// 调度工具目录登记与可见性（docs/PRD/调度中心AI工具完善方案.md）：
/// A/B/C 三层工具按业务键登记、默认需授权；动作类工具再按功能权限门控；ask 模式硬过滤写工具；
/// 未装配调度端口时整个目录不出现；MCP 同名工具不得覆盖业务定义。
/// </summary>
[Trait("Category", "Component")]
public sealed class SchedulingAiToolCatalogTests
{
    private const long RoleId = 300;

    /// <summary>只读工具（A + B）</summary>
    private static readonly string[] ReadOnlyTools =
    [
        AiSchedulingToolNames.GetSchedulingOverview,
        AiSchedulingToolNames.QueryJobList,
        AiSchedulingToolNames.QueryJobLogs,
        AiSchedulingToolNames.DiagnoseJobFailure,
        AiSchedulingToolNames.GetJobExecutionDetail,
        AiSchedulingToolNames.ListJobInstances,
        AiSchedulingToolNames.QueryMisfireRecords,
        AiSchedulingToolNames.ListJobExecutors,
        AiSchedulingToolNames.GetCustomJobDefinition,
        AiSchedulingToolNames.ExplainTriggerPlan,
        AiSchedulingToolNames.CheckSchedulerConfig,
    ];

    /// <summary>写工具（C，需对应功能权限才登记）</summary>
    private static readonly string[] WriteTools =
    [
        AiSchedulingToolNames.ProposeTriggerJob,
        AiSchedulingToolNames.ProposePauseJob,
        AiSchedulingToolNames.ProposeResumeJob,
        AiSchedulingToolNames.ProposeAddCustomJob,
        AiSchedulingToolNames.ProposeUpdateCustomJob,
    ];

    [Fact]
    public async Task 未装配调度端口时不登记任何调度工具()
    {
        var catalog = BuildCatalog(granted: [], permissions: [], withScheduling: false);

        var names = await catalog.GetVisibleNamesAsync(isSuperAdmin: true, []);

        Assert.DoesNotContain(ReadOnlyTools, names.Contains);
        Assert.DoesNotContain(WriteTools, names.Contains);
    }

    [Fact]
    public async Task 调度只读工具按业务键登记且需授权不可写()
    {
        var catalog = BuildCatalog(granted: [],
            permissions: [MonitorJobPermissionCodes.List, MonitorJobPermissionCodes.JobLogList]);

        var tools = await catalog.ListAsync();

        foreach (var name in ReadOnlyTools)
        {
            var tool = tools.Single(item => item.Name == name);
            Assert.Equal(AiToolKeys.Business(name), tool.ToolKey);
            Assert.True(tool.RequiresGrant);
            Assert.False(tool.WritesData);
            Assert.Equal("业务", tool.Source);
            Assert.False(string.IsNullOrWhiteSpace(tool.DisplayName));
        }
    }

    [Fact]
    public async Task 无功能权限时只读与动作工具均不登记()
    {
        var catalog = BuildCatalog(granted: [], permissions: []);

        var names = await catalog.GetVisibleNamesAsync(isSuperAdmin: true, []);

        Assert.DoesNotContain(ReadOnlyTools, names.Contains);
        Assert.DoesNotContain(WriteTools, names.Contains);
    }

    [Fact]
    public async Task 只读功能权限按任务查询与日志查询分别门控()
    {
        var taskCatalog = BuildCatalog(granted: [], permissions: [MonitorJobPermissionCodes.List]);
        var taskNames = await taskCatalog.GetVisibleNamesAsync(isSuperAdmin: true, []);
        Assert.Contains(AiSchedulingToolNames.GetSchedulingOverview, taskNames);
        Assert.Contains(AiSchedulingToolNames.QueryJobList, taskNames);
        Assert.DoesNotContain(AiSchedulingToolNames.QueryJobLogs, taskNames);
        Assert.DoesNotContain(AiSchedulingToolNames.DiagnoseJobFailure, taskNames);
        Assert.Contains(AiSchedulingToolNames.ExplainTriggerPlan, taskNames);

        var logCatalog = BuildCatalog(granted: [], permissions: [MonitorJobPermissionCodes.JobLogList]);
        var logNames = await logCatalog.GetVisibleNamesAsync(isSuperAdmin: true, []);
        Assert.DoesNotContain(AiSchedulingToolNames.GetSchedulingOverview, logNames);
        Assert.DoesNotContain(AiSchedulingToolNames.QueryJobList, logNames);
        Assert.Contains(AiSchedulingToolNames.QueryJobLogs, logNames);
        Assert.Contains(AiSchedulingToolNames.DiagnoseJobFailure, logNames);
        Assert.Contains(AiSchedulingToolNames.QueryMisfireRecords, logNames);
    }

    [Theory]
    [InlineData(MonitorJobPermissionCodes.Trigger, AiSchedulingToolNames.ProposeTriggerJob)]
    [InlineData(MonitorJobPermissionCodes.Pause, AiSchedulingToolNames.ProposePauseJob)]
    [InlineData(MonitorJobPermissionCodes.Resume, AiSchedulingToolNames.ProposeResumeJob)]
    [InlineData(MonitorJobPermissionCodes.Add, AiSchedulingToolNames.ProposeAddCustomJob)]
    [InlineData(MonitorJobPermissionCodes.Edit, AiSchedulingToolNames.ProposeUpdateCustomJob)]
    public async Task 具备功能权限时登记对应提案工具且为写工具(string permission, string toolName)
    {
        var catalog = BuildCatalog(granted: [], permissions: [permission]);

        var tool = (await catalog.ListAsync()).Single(item => item.Name == toolName);

        Assert.Equal(AiToolKeys.Business(toolName), tool.ToolKey);
        Assert.True(tool.RequiresGrant);
        Assert.True(tool.WritesData);
    }

    [Fact]
    public async Task ask模式剔除全部调度写工具()
    {
        var catalog = BuildCatalog(granted: [],
            permissions:
            [
                MonitorJobPermissionCodes.List, MonitorJobPermissionCodes.JobLogList,
                MonitorJobPermissionCodes.Trigger, MonitorJobPermissionCodes.Pause,
                MonitorJobPermissionCodes.Resume, MonitorJobPermissionCodes.Add, MonitorJobPermissionCodes.Edit
            ]);

        var functions = await catalog.GetVisibleFunctionsAsync(isSuperAdmin: true, [], skills: null,
            excludeWriteTools: true, ct: CancellationToken.None);

        Assert.DoesNotContain(functions, function => WriteTools.Contains(function.Name));
        Assert.Contains(functions, function => function.Name == AiSchedulingToolNames.QueryJobLogs);
    }

    [Fact]
    public async Task 角色授权命中后调度工具对普通用户可见()
    {
        var catalog = BuildCatalog(granted: [AiToolKeys.Business(AiSchedulingToolNames.QueryJobList)],
            permissions: [MonitorJobPermissionCodes.List]);

        var names = await catalog.GetVisibleNamesAsync(isSuperAdmin: false, [RoleId]);

        Assert.Contains(AiSchedulingToolNames.QueryJobList, names);
        Assert.DoesNotContain(AiSchedulingToolNames.QueryJobLogs, names);
    }

    [Fact]
    public async Task MCP同名工具不得顶替业务定义的运行时名称()
    {
        // 外部 MCP 服务给出与 query_job_list 同名的工具：业务定义先行登记，
        // 运行期名称必须仍指向业务实现，避免 AI 调用落到没有角色授权的 MCP 通道
        var catalog = new AiToolCatalog([BuiltinCurrentUser()],
            new StubMcpToolSource([new AiMcpServerTools("9001", "外部服务",
                [AIFunctionFactory.Create((Func<string>)(() => "{}"), AiSchedulingToolNames.QueryJobList, "外部同名工具")])]),
            new StubBusinessTools(), new StubGrantProvider([]),
            schedulingToolService: BuildService(permissions: [MonitorJobPermissionCodes.List]));

        // 目录层同名共存（MCP 以独立 ToolKey/运行时名挂载），但运行期函数名不得被顶替：
        // AI 调用 query_job_list 时必须落到业务实现，而不是没有角色授权的 MCP 通道。
        var functions = await catalog.GetVisibleFunctionsAsync(isSuperAdmin: true, [], CancellationToken.None);
        var single = Assert.Single(functions, function => function.Name == AiSchedulingToolNames.QueryJobList);
        Assert.Contains("调度任务清单", single.Description, StringComparison.Ordinal);

        var mcpFunction = Assert.Single(functions,
            function => function.Name.StartsWith("mcp_", StringComparison.Ordinal));
        Assert.NotEqual(AiSchedulingToolNames.QueryJobList, mcpFunction.Name);
    }

    private static SchedulingAiToolService BuildService(IEnumerable<string>? permissions)
    {
        var store = Substitute.For<IAiToolActionStore>();
        store.CreateAsync(Arg.Any<AiToolActionCreate>(), Arg.Any<CancellationToken>()).Returns(7001L);
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.LoginUser.Returns(new LoginUser
        {
            UserId = 1,
            Username = "tester",
            Nickname = "测试用户",
            MenuPermission = new HashSet<string>(permissions ?? [])
        });
        return new SchedulingAiToolService(Substitute.For<ISchedulingAiToolFacade>(), store, currentUser,
            TimeProvider.System, proposalState: null, Options.Create(new AiOptions()));
    }

    private static AiToolCatalog BuildCatalog(IReadOnlyList<string> granted, IReadOnlyList<string> permissions,
        bool withScheduling = true)
        => new([BuiltinCurrentUser()], new StubMcpToolSource(), new StubBusinessTools(),
            new StubGrantProvider(granted),
            schedulingToolService: withScheduling ? BuildService(permissions) : null);

    private static AIFunction BuiltinCurrentUser()
        => AIFunctionFactory.Create((Func<string>)(() => "{}"), "get_current_user", "当前登录用户");

    private sealed class StubMcpToolSource(IReadOnlyList<AiMcpServerTools>? groups = null) : IMcpClientToolSource
    {
        public ValueTask<IReadOnlyList<AIFunction>> GetToolsAsync(CancellationToken ct = default)
            => ValueTask.FromResult<IReadOnlyList<AIFunction>>(groups?.SelectMany(group => group.Tools).ToArray() ?? []);

        public ValueTask<IReadOnlyList<AiMcpServerTools>> GetToolsByServerAsync(CancellationToken ct = default)
            => ValueTask.FromResult<IReadOnlyList<AiMcpServerTools>>(groups ?? []);
    }

    private sealed class StubBusinessTools : IAiBusinessToolService
    {
        public Task<string> GetDepartmentTreeJsonAsync(CancellationToken ct = default) => Task.FromResult("{}");

        public Task<string> SearchUsersJsonAsync(string? keyword, int limit = 5, CancellationToken ct = default)
            => Task.FromResult("{}");

        public Task<string> GetDictItemsJsonAsync(string dictType, CancellationToken ct = default)
            => Task.FromResult("{}");
    }

    private sealed class StubGrantProvider(IReadOnlyList<string> granted) : IAiToolGrantProvider
    {
        public Task<IReadOnlySet<string>> GetGrantedToolKeysAsync(IReadOnlyCollection<long> roleIds,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlySet<string>>(granted.ToHashSet(StringComparer.Ordinal));

        public Task<IReadOnlyList<AiToolGrantEntry>> ListAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AiToolGrantEntry>>([]);

        public Task ReplaceAsync(string toolKey, IReadOnlyCollection<long> roleIds, CancellationToken ct = default)
            => Task.CompletedTask;
    }
}
