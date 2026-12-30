using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components.Nodes;
using MudAdmin.Modules.AiOrchestration.Runtime;
using NSubstitute;

namespace MudAdmin.Modules.AiOrchestration.Tests.Runtime;

/// <summary>
/// 回放基础用例：种子画布注入执行器后，已完成节点不得重复执行（不触发模型/工具副作用），
/// 调度从其就绪边界继续；这是确定性重放与任意事件点 fork 的骨架。
/// </summary>
public class AiReplayFoundationTests
{
    private static readonly AiWorkflowCompiler _compiler = AiWorkflowCompilerForTest.Create();

    [Fact]
    public async Task 回放种子画布应跳过已完成节点并从就绪边界继续()
    {
        var sink = new FakeSink();
        var model = Substitute.For<IAiNodeModelInvoker>();
        var workflow = Build(
            N(Begin("b"), Llm("m", """{"modelKey":"model-a","systemInstruction":"你是助手"}"""),
                Message("msg", """{"template":"{{m.content}}","terminal":true}""")),
            E(Seq("b", "m"), Seq("m", "msg")));

        var seed = new AiCanvasState { RunId = 7, RunKey = "run-key" };
        seed.SetOutput("m", new AiNodeOutput("冻结回答", "model-b", 3, 4));
        seed.MarkCompleted("m");

        var result = await RunAsync(workflow, CreatePorts(model), seed, sink);

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        Assert.Equal("冻结回答", result.Canvas.FinalOutput?.Content);
        await model.DidNotReceiveWithAnyArgs().InvokeAsync(default!, default);
    }

    [Fact]
    public async Task 回放种子画布应保留冻结变量供下游模板渲染()
    {
        var sink = new FakeSink();
        var workflow = Build(
            N(Begin("b"),
                Variable("v", """{"assignments":[{"name":"who","valueTemplate":"小明","type":"string"}]}"""),
                Message("m", """{"template":"你好，{{who}}","terminal":true}""")),
            E(Seq("b", "v"), Seq("v", "m")),
            Variables(("who", "string")));

        var seed = new AiCanvasState { RunId = 7, RunKey = "run-key" };
        seed.SetVariable("who", JsonElementParse("\"小明\""));
        seed.SetOutput("v", new AiNodeOutput(string.Empty));
        seed.MarkCompleted("v");

        var result = await RunAsync(workflow, CreatePorts(), seed, sink);

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        Assert.Equal("你好，小明", result.Canvas.FinalOutput?.Content);
    }

    private static async Task<AiWorkflowRunResult> RunAsync(
        AiCompiledWorkflow workflow, AiNodePorts ports, AiCanvasState seed, FakeSink sink)
    {
        var runner = new AiWorkflowRunner(
            Options.Create(new AiOrchestrationOptions { MaxConcurrentNodes = 1 }),
            AiNodeHandlerSet.CreateDefault(),
            TimeProvider.System, NullLogger<AiNodeExecutionContext>.Instance,
            Substitute.For<MudAdmin.Modules.AiOrchestration.Application.Ports.IAiWorkflowRunStore>());

        var request = new AiWorkflowRunRequest(7, "run-key", "chat", 1, 2, "session-1", 42, "tester",
            "hi", null, [], new AiAgentKnowledgeConfig(), 100, BudgetTokens: 0);

        return await runner.ExecuteAsync(workflow, request, ports, seedCanvas: seed);
    }

    private static AiNodePorts CreatePorts(IAiNodeModelInvoker? model = null)
    {
        model ??= Substitute.For<IAiNodeModelInvoker>();

        var tool = Substitute.For<IAiToolInvoker>();
        tool.InvokeAsync(Arg.Any<AiToolInvokeRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiToolInvokeResult("{}"));

        var retrieval = Substitute.For<IKnowledgeRetriever>();

        var quota = Substitute.For<IAiNodeQuotaPort>();
        quota.ReserveAsync(Arg.Any<AiNodeQuotaRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeQuotaLease("lease-1", "model-a", 16));

        var mask = Substitute.For<IAiNodeContentMaskPort>();
        mask.MaskAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<string>()));

        return new AiNodePorts(model, Substitute.For<IAiNodeAgentRunner>(), tool, retrieval, quota, mask);
    }

    private static AiCompiledWorkflow Build(AiWorkflowNode[] nodes, AiWorkflowEdge[] edges,
        params (string Name, string Type)[] variables)
    {
        Dictionary<string, AiWorkflowVariable>? declared = variables.Length == 0
            ? null
            : variables.ToDictionary(static item => item.Name,
                static item => new AiWorkflowVariable(item.Type), StringComparer.Ordinal);
        return _compiler.BuildExecutable(
            new AiWorkflowDsl(AiWorkflowDsl.SupportedSchemaVersion, nodes, edges, Variables: declared));
    }

    private static JsonElement JsonElementParse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static AiWorkflowNode[] N(params AiWorkflowNode[] nodes) => nodes;

    private static (string Name, string Type)[] Variables(params (string Name, string Type)[] variables)
        => variables;

    private static AiWorkflowEdge[] E(params AiWorkflowEdge[] edges) => edges;

    private static AiWorkflowNode Begin(string id) => new(id, AiNodeTypes.Begin, $"{id}-开始");

    private static AiWorkflowNode Llm(string id, string parameters) =>
        new(id, AiNodeTypes.Llm, $"{id}-大模型", JsonElementParse(parameters));

    private static AiWorkflowNode Variable(string id, string parameters) =>
        new(id, AiNodeTypes.Variable, $"{id}-变量", JsonElementParse(parameters));

    private static AiWorkflowNode Message(string id, string parameters) =>
        new(id, AiNodeTypes.Message, $"{id}-消息", JsonElementParse(parameters));

    private static AiWorkflowEdge Seq(string from, string to) => new(from, to, AiEdgeKinds.Sequential);

    private sealed class FakeSink : IAiExecutionEventSink
    {
        public ValueTask ModelCalledAsync(AiModelCallEvent model, CancellationToken ct = default)
            => ValueTask.CompletedTask;

        public ValueTask ToolInvokedAsync(AiToolCallEvent tool, CancellationToken ct = default)
            => ValueTask.CompletedTask;

        public ValueTask ProposalConfirmedAsync(AiProposalConfirmedEvent proposal, CancellationToken ct = default)
            => ValueTask.CompletedTask;
    }
}
