using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Middleware;
using MudAdmin.AI.Orchestration;
using MudAdmin.AI.Tools;
using MudAdmin.Application.AI.Ports;
using MudAdmin.SharedKernel.Options;

using NSubstitute;

using MudAdmin.AI.Tools.Sources;
namespace MudAdmin.UnitTests.AI;

/// <summary>编排节点工具集双趟并集装配：白名单/all 模式、写过滤边界、MCP/子智能体合并与单工具直调。</summary>
public sealed class AiNodeToolsetBuilderTests
{
    private const long SelfAgentId = 1_800_000_000_000_001L;
    private const long SubAId = 1_800_000_000_000_002L;
    private const long SubBId = 1_800_000_000_000_003L;
    private const string McpRuntimeFunctionName = "mcp_7_abcd1234";

    [Fact]
    public async Task whitelist空普通工具名单时仅挂载显式MCP与子智能体且写开关不误伤MCP()
    {
        var builder = CreateBuilder(out _);

        var build = await builder.BuildForAgentAsync(Call(),
            new AiNodeAgentToolsetSpec(AiNodeToolModes.Whitelist, [], [7L], [SubAId], AllowWriteTools: false),
            autoRun: null, CancellationToken.None);

        var names = build.Tools.Select(static tool => tool.Name).ToArray();
        Assert.Equal(2, names.Length);
        Assert.Contains(McpRuntimeFunctionName, names);
        Assert.Contains($"agent_{SubAId}", names);
    }

    [Fact]
    public async Task whitelist白名单普通写工具仅在allowWriteTools开启时挂载()
    {
        var builder = CreateBuilder(out _);

        var readOnly = await builder.BuildForAgentAsync(Call(),
            new AiNodeAgentToolsetSpec(AiNodeToolModes.Whitelist, ["normal_read", "normal_write"], null, null, false),
            null, CancellationToken.None);
        var withWrite = await builder.BuildForAgentAsync(Call(),
            new AiNodeAgentToolsetSpec(AiNodeToolModes.Whitelist, ["normal_read", "normal_write"], null, null, true),
            null, CancellationToken.None);

        Assert.Equal(["normal_read"], readOnly.Tools.Select(static t => t.Name).ToArray());
        Assert.Equal(["normal_read", "normal_write"],
            withWrite.Tools.Select(static t => t.Name).OrderBy(static n => n, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task all模式只扩普通工具不隐式挂载未声明MCP且技能键被剔除()
    {
        var builder = CreateBuilder(out _);

        var readOnly = await builder.BuildForAgentAsync(Call(),
            new AiNodeAgentToolsetSpec(AiNodeToolModes.All, ["normal_read"], null, null, AllowWriteTools: false),
            autoRun: null, CancellationToken.None);
        var withWrite = await builder.BuildForAgentAsync(Call(),
            new AiNodeAgentToolsetSpec(AiNodeToolModes.All, null, null, null, AllowWriteTools: true),
            autoRun: null, CancellationToken.None);

        Assert.Equal(["normal_read"], readOnly.Tools.Select(static t => t.Name).ToArray());
        Assert.Equal(["normal_read", "normal_write"],
            withWrite.Tools.Select(static t => t.Name).OrderBy(static n => n, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task 子智能体解析排除自引用与graph与未发布项并保持请求声明顺序()
    {
        var builder = CreateBuilder(out var runtime);

        var build = await builder.BuildForAgentAsync(Call(),
            new AiNodeAgentToolsetSpec(AiNodeToolModes.Whitelist, [], null,
                [SubBId, SelfAgentId, SubAId, SubBId, 999L], AllowWriteTools: false),
            autoRun: null, CancellationToken.None);

        var subNames = build.Tools.Select(static tool => tool.Name)
            .Where(static name => name.StartsWith("agent_", StringComparison.Ordinal)).ToArray();
        Assert.Equal([$"agent_{SubBId}", $"agent_{SubAId}"], subNames);
        await runtime.Received(1).ListPublishedByIdsAsync(
            Arg.Is<IReadOnlyCollection<long>>(ids => ids.Count == 4 && ids.Contains(SubAId) && ids.Contains(999L)),
            "admin", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 单工具入口支持MCP运行期函数名直调且不受普通白名单影响()
    {
        var builder = CreateBuilder(out _);

        var mcpToolset = await builder.BuildForSingleToolAsync(Call(), McpRuntimeFunctionName,
            autoRun: null, CancellationToken.None);
        var normalToolset = await builder.BuildForSingleToolAsync(Call(), "normal_write",
            autoRun: null, CancellationToken.None);

        Assert.Equal([McpRuntimeFunctionName], mcpToolset.Tools.Select(static t => t.Name).ToArray());
        Assert.Equal(["normal_write"], normalToolset.Tools.Select(static t => t.Name).ToArray());
    }

    private static AiNodeToolsetBuilder CreateBuilder(out IAiAgentRuntimeReader runtime)
    {
        var currentUser = Substitute.For<ICurrentUser>();
        currentUser.IsAdmin.Returns(true);
        currentUser.UserId.Returns(42L);

        runtime = Substitute.For<IAiAgentRuntimeReader>();
        runtime.ListPublishedByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<string?>(),
                Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<AiPublishedAgent>>(
                ((IReadOnlyCollection<long>)call[0]!)
                    .Where(id => id is SubAId or SubBId or SelfAgentId)
                    .Select(Published).ToArray()));
        var domain = new StubClientDomain("admin");

        var options = new Monitor<AiOptions>(new AiOptions());
        var catalog = new AiToolCatalog([new Source()], Substitute.For<IAiToolGrantProvider>(), options,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<AiToolCatalog>.Instance);

        return new AiNodeToolsetBuilder(catalog, currentUser, options, new AiMiddlewarePipeline([], []),
            TimeProvider.System, runtime, domain, subAgentInvoker: null!);
    }

    private static AiPublishedAgent Published(long id)
        => new(id, id + 1, $"agent-{id}", $"子智能体{id}", null, 1, "hash",
            new AiAgentSnapshot("single", "chat-main",
                new AiAgentPromptSnapshot("system.assistant", 1, "提示"),
                new AiAgentModelParameters(), new AiAgentKnowledgeConfig(),
                new AiAgentSkillsConfig(), new AiAgentOrchestrationConfig(),
                new AiAgentBasicConfig(), OrchestrationMode: id == SelfAgentId ? AiOrchestrationModes.Graph
                    : AiOrchestrationModes.Config),
            []);

    private static AiNodeCallContext Call()
        => new(10, "run-10", SelfAgentId, 20, null, "n1", AiNodeTypes.Agent, "chat");

    private sealed class StubClientDomain(string? domain) : ICurrentClientDomain
    {
        public ValueTask<string?> GetDomainAsync(CancellationToken cancellationToken = default) => new(domain);
    }

    private sealed class Monitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;

        public T Get(string? name) => value;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed class Source : IAiToolSource
    {
        public string Key => "test-source";

        public Task<IReadOnlyList<AiToolFunction>> GetFunctionsAsync(AiToolSourceContext context,
            CancellationToken ct)
        {
            var items = new List<AiToolFunction>
            {
                Normal("normal_read", AiToolKeys.Builtin("normal_read"), AiToolCapability.ReadOnly),
                Normal("normal_write", AiToolKeys.Business("normal_write"), AiToolCapability.WritesFiles)
            };

            // 模拟技能来源：Skills 非 null 但 ToolNames 为空时只放行 MCP
            if (context.Skills?.ToolNames is null)
            {
                items.Add(new AiToolFunction(
                    new AiToolDescriptor("skill_x", "技能", "技能", "技能", AiToolKeys.Skill("x"), true),
                    AIFunctionFactory.Create((Func<string>)(() => "ok"), "skill_x")));
            }

            var includeMcp = context.Skills?.McpServerIds is null || context.Skills.McpServerIds.Contains("7");
            if (includeMcp)
            {
                items.Add(new AiToolFunction(
                    new AiToolDescriptor("mcp_raw", "MCP", "MCP", "MCP", AiToolKeys.Mcp("7", "mcp_raw"),
                        true, AiToolCapability.WritesFiles),
                    AIFunctionFactory.Create((Func<string>)(() => "ok"), McpRuntimeFunctionName)));
            }

            foreach (var sub in context.SubAgents)
            {
                var name = $"agent_{sub.AgentId}";
                items.Add(new AiToolFunction(
                    new AiToolDescriptor(name, sub.Name, "子智能体", "子智能体", AiToolKeys.Agent(sub.AgentId), true),
                    AIFunctionFactory.Create((Func<string>)(() => "ok"), name)));
            }

            return Task.FromResult<IReadOnlyList<AiToolFunction>>(items);
        }

        private static AiToolFunction Normal(string name, string toolKey, AiToolCapability capability)
            => new(new AiToolDescriptor(name, name, name, "内置", toolKey, false, capability),
                AIFunctionFactory.Create((Func<string>)(() => "ok"), name));
    }
}
