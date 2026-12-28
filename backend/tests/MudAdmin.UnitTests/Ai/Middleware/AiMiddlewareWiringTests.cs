using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using NSubstitute;

using MudAdmin.AI;
using MudAdmin.AI.Chat.Turns;
using MudAdmin.AI.Middleware;
using MudAdmin.AI.Tools;
using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Application.Ai.Ports;
using MudAdmin.SharedKernel.Options;

using MudAdmin.AI.Tools.Sources;
namespace MudAdmin.UnitTests.Ai.Middleware;

/// <summary>
/// 中间件管道装配回归：六钩子派发顺序、直返表合并口径与工具洋葱方向。
/// 覆盖「定义了但未接入」类缺陷（BeforeModelRewrite/ContributeReturnDirectly）。
/// </summary>
public sealed class AiMiddlewareWiringTests
{
    [Fact]
    public async Task BeforeModelRewrite_按Order升序链式改写内容()
    {
        var log = new List<string>();
        var pipeline = new AiMiddlewarePipeline(
            [new RecordingMiddleware(200, "后", log), new RecordingMiddleware(100, "先", log)], []);

        var result = await pipeline.BeforeModelRewriteAsync(Scope(), "原文", CancellationToken.None);

        Assert.Equal("原文-先-后", result);
        Assert.Equal(["rewrite:先", "rewrite:后"], log);
    }

    [Fact]
    public async Task 配置覆盖_按中间件类型名改写顺序()
    {
        var log = new List<string>();
        var options = Substitute.For<IOptionsMonitor<AiOptions>>();
        options.CurrentValue.Returns(new AiOptions
        {
            Middleware = new AiMiddlewareOptions
            {
                Order = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                {
                    ["OtherRecordingMiddleware"] = 50
                }
            }
        });
        var pipeline = new AiMiddlewarePipeline(
            [new RecordingMiddleware(100, "先", log), new OtherRecordingMiddleware(200, "后", log)], [], options);

        await pipeline.BeforeModelRewriteAsync(Scope(), "原文", CancellationToken.None);

        Assert.Equal(["rewrite:后", "rewrite:先"], log);
    }

    [Fact]
    public async Task 配置缺失或未知键_保持默认顺序()
    {
        var log = new List<string>();
        var options = Substitute.For<IOptionsMonitor<AiOptions>>();
        options.CurrentValue.Returns(new AiOptions
        {
            Middleware = new AiMiddlewareOptions
            {
                Order = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                {
                    ["NotRegistered"] = 1,
                    ["OtherRecordingMiddleware"] = 0
                }
            }
        });
        var pipeline = new AiMiddlewarePipeline(
            [new RecordingMiddleware(100, "先", log), new OtherRecordingMiddleware(200, "后", log)], [], options);

        await pipeline.BeforeModelRewriteAsync(Scope(), "原文", CancellationToken.None);

        Assert.Equal(["rewrite:先", "rewrite:后"], log);
    }

    [Fact]
    public async Task WrapModel_Order小者位于最外层()
    {
        var log = new List<string>();
        var pipeline = new AiMiddlewarePipeline(
            [new RecordingMiddleware(200, "后", log), new RecordingMiddleware(100, "先", log)], []);

        await pipeline.WrapModelAsync(Scope(), Plan(),
            (_, _) => new ValueTask<AiModelRunResult>(new AiModelRunResult("ok", null, 1, 1)),
            CancellationToken.None);

        Assert.Equal(["wrap:先", "wrap:后"], log);
    }

    [Fact]
    public async Task BuildToolInvoker_Order小者位于最外层()
    {
        var log = new List<string>();
        var pipeline = new AiMiddlewarePipeline(
            [new RecordingMiddleware(200, "后", log), new RecordingMiddleware(100, "先", log)], []);

        var invoker = pipeline.BuildToolInvoker(Scope());
        var function = AIFunctionFactory.Create((string value) => value, "echo", "回显");
        await invoker(new AiToolInvocation(Descriptor(), function, new AIFunctionArguments
        {
            ["value"] = "x"
        }), CancellationToken.None);

        Assert.Equal(["tool:先", "tool:后"], log);
    }

    [Fact]
    public void 直返表_按贡献顺序合并且重复键保留首份()
    {
        var pipeline = new AiMiddlewarePipeline([],
            [new ReturnDirectlyContributor(true, new Dictionary<string, string> { ["甲"] = "一", ["乙"] = "二" }),
                new ReturnDirectlyContributor(true, new Dictionary<string, string> { ["乙"] = "覆盖", ["丙"] = "三" }),
                new ReturnDirectlyContributor(false, null)]);

        var table = pipeline.CollectReturnDirectlyTables(Request());

        Assert.Equal(["一", "三"], new[] { table["甲"], table["丙"] });
        Assert.Equal("二", table["乙"]);
        Assert.Equal(3, table.Count);
    }

    private static AiTurnAttemptScope Scope() => new()
    {
        ToolScope = new AiTurnToolScope
        {
            UserId = 1,
            SessionId = "session",
            Proposals = new AiToolProposalState(),
            DocumentBudget = new AiDocumentTurnBudget(new AiDocumentToolOptions()),
            SkillResourceBudget = new AiSkillResourceTurnBudget(new AiSkillOptions()),
            SkillResourceCache = new Dictionary<string, (long Bytes, string Content)>(),
            Retrieval = new AiRetrievalLedger()
        },
        ToolBudget = new AiToolTurnBudget(new AiToolRuntimeOptions()),
        ToolTimeout = TimeSpan.FromSeconds(5),
        ToolHardCap = 1_000,
        SubContext = null,
        SubAgentNames = new Dictionary<long, string>(),
        Retrieval = new AiRetrievalLedger()
    };

    private static AiTurnAttemptPlan Plan() => new(null!, null!, null!, "指令", "chat",
        new AiAgentModelParameters(null, null, null, null, null), [], [], false, null!, Scope(),
        DirectReply: null, ContextBreakdownJson: null);

    private static AiToolDescriptor Descriptor()
        => new("echo", "回显", "回显入参", "builtin", "builtin:echo", RequiresGrant: false);

    private static AiTurnToolsetRequest Request() => new(false, [], null, false, null, [], null, null,
        Scope().ToolScope, IncludeAllSubAgents: false, IncludeAllSkills: false, AutoExecutableWriteTools: null);

    /// <summary>记录调用顺序的探针中间件：Order 升序，标签用于断言先后。</summary>
    private sealed class RecordingMiddleware(int order, string tag, List<string> log) : IAiTurnMiddleware
    {
        public int Order => order;

        public ValueTask<string> BeforeModelRewriteAsync(AiTurnAttemptScope scope, string content,
            CancellationToken ct)
        {
            log.Add($"rewrite:{tag}");
            return new ValueTask<string>(content + $"-{tag}");
        }

        public async ValueTask<T> WrapModelAsync<T>(AiTurnAttemptScope scope, AiTurnAttemptPlan plan,
            Func<AiTurnAttemptPlan, CancellationToken, ValueTask<T>> next, CancellationToken ct)
        {
            log.Add($"wrap:{tag}");
            return await next(plan, ct).ConfigureAwait(false);
        }

        public async ValueTask<AiToolExecution> ToolInvokeAsync(AiTurnAttemptScope scope,
            AiToolInvocation invocation, AiToolInvokeNext next, CancellationToken ct)
        {
            log.Add($"tool:{tag}");
            return await next(invocation, ct).ConfigureAwait(false);
        }
    }

    /// <summary>第二个探针类型：用于验证顺序覆盖只命中指定中间件类型。</summary>
    private sealed class OtherRecordingMiddleware(int order, string tag, List<string> log) : IAiTurnMiddleware
    {
        public int Order => order;

        public ValueTask<string> BeforeModelRewriteAsync(AiTurnAttemptScope scope, string content,
            CancellationToken ct)
        {
            log.Add($"rewrite:{tag}");
            return new ValueTask<string>(content + $"-{tag}");
        }
    }

    /// <summary>直返表贡献者探针：<paramref name="table"/> 为 null 表示不贡献。</summary>
    private sealed class ReturnDirectlyContributor(bool contributes,
        Dictionary<string, string>? table) : IToolContributor
    {
        public bool ContributeReturnDirectly(AiTurnToolsetRequest request,
            out IReadOnlyDictionary<string, string>? contributed)
        {
            contributed = contributes ? table : null;
            return contributes;
        }
    }
}
