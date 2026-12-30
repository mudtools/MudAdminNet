using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components.Nodes;
using MudAdmin.Modules.AiOrchestration.Persistence;
using MudAdmin.Modules.AiOrchestration.Runtime;
using NSubstitute;

namespace MudAdmin.Modules.AiOrchestration.Tests.Runtime;

/// <summary>
/// 执行事件收录判据用例：
/// 模型调用只记元信息（不含原始响应正文）、工具调用只记摘要；
/// 节点起止/分支/变量/检查点等调度器事件与细粒度端口事件互补且不重复承载正文；
/// 分支门命中结果必须落事件，供回放冻结复现路由。
/// </summary>
public class AiExecutionEventRecordingTests
{
    private static readonly AiWorkflowCompiler _compiler = AiWorkflowCompilerForTest.Create();

    [Fact]
    public async Task LLM节点运行应收录模型调用元信息且不含响应正文()
    {
        var sink = new FakeSink();
        var workflow = Build(
            N(Begin("b"), Llm("m", """{"modelKey":"model-a","systemInstruction":"你是助手"}"""),
                Message("msg", """{"template":"{{m.content}}","terminal":true}""")),
            E(Seq("b", "m"), Seq("m", "msg")));

        await RunAsync(workflow, sink: sink);

        var model = Assert.Single(sink.Models);
        Assert.Equal("m", model.NodeId);
        Assert.Equal(AiNodeTypes.Llm, model.NodeType);
        Assert.Equal("model-a", model.RequestedModelKey);
        Assert.Equal("model-b", model.ActualModelKey);
        Assert.Equal(10, model.InputTokens);
        Assert.Equal(5, model.OutputTokens);
    }

    [Fact]
    public async Task Tool节点运行应收录工具调用与结果摘要()
    {
        var sink = new FakeSink();
        var workflow = Build(
            N(Begin("b"), Tool("t", """{"toolName":"search_doc","argumentsTemplate":"{}"}"""),
                Message("msg", """{"template":"{{t.content}}","terminal":true}""")),
            E(Seq("b", "t"), Seq("t", "msg")));

        await RunAsync(workflow, sink: sink);

        var tool = Assert.Single(sink.Tools);
        Assert.Equal("t", tool.NodeId);
        Assert.Equal("search_doc", tool.ToolName);
        Assert.False(tool.Failed);
        Assert.True(tool.ResultChars > 0);
    }

    [Fact]
    public async Task 模型事件载荷不得包含原始响应正文()
    {
        var store = new FakeEventStore();
        var recorder = CreateRecorder(store);

        await ((IAiExecutionEventSink)recorder).ModelCalledAsync(
            new AiModelCallEvent(7, "m", AiNodeTypes.Llm, "model-a", "model-b", 10, 5, null, 0, 12));

        var write = Assert.Single(store.Writes);
        Assert.Equal(AiExecutionEventTypes.ModelCall, write.EventType);
        using var payload = JsonDocument.Parse(write.PayloadJson);
        Assert.False(payload.RootElement.TryGetProperty("Content", out _));
        Assert.False(payload.RootElement.TryGetProperty("content", out _));
        // 落库口径为 camelCase（JsonDefaults.Storage），断言按存储键名读取。
        Assert.Equal("model-a", payload.RootElement.GetProperty("requestedModelKey").GetString());
        Assert.Equal(10, payload.RootElement.GetProperty("inputTokens").GetInt32());
    }

    [Fact]
    public async Task 工具事件应为调用与结果两条且只承载摘要()
    {
        var store = new FakeEventStore();
        var recorder = CreateRecorder(store);

        await ((IAiExecutionEventSink)recorder).ToolInvokedAsync(
            new AiToolCallEvent(7, "t", "search_doc", 12, 34, Failed: false, 6));

        Assert.Equal(2, store.Writes.Count);
        Assert.Equal([AiExecutionEventTypes.ToolInvoke, AiExecutionEventTypes.ToolResult],
            store.Writes.Select(static write => write.EventType).ToArray());

        using var invoke = JsonDocument.Parse(store.Writes[0].PayloadJson);
        Assert.Equal("search_doc", invoke.RootElement.GetProperty("toolName").GetString());
        Assert.Equal(12, invoke.RootElement.GetProperty("argumentsChars").GetInt32());
        Assert.False(invoke.RootElement.TryGetProperty("ArgumentsJson", out _));

        using var result = JsonDocument.Parse(store.Writes[1].PayloadJson);
        Assert.Equal(34, result.RootElement.GetProperty("resultChars").GetInt32());
        Assert.False(result.RootElement.TryGetProperty("ResultContent", out _));
    }

    [Fact]
    public async Task 分支门节点完成事件应携带命中后继()
    {
        var store = new FakeEventStore();
        var recorder = CreateRecorder(store);
        var node = Build(N(Begin("b")), E()).Begin;
        var data = new AiNodeExecutionData("ignored", NextNodeId: "d1");

        await recorder.NodeFinishedAsync(node, data, cursor: 3);

        var write = Assert.Single(store.Writes);
        Assert.Equal(AiExecutionEventTypes.NodeFinished, write.EventType);
        using var payload = JsonDocument.Parse(write.PayloadJson);
        Assert.Equal("d1", payload.RootElement.GetProperty("nextNodeId").GetString());
        Assert.False(payload.RootElement.TryGetProperty("Assignments", out _));
    }

    private static async Task<AiWorkflowRunResult> RunAsync(
        AiCompiledWorkflow workflow, IAiExecutionEventSink? sink = null)
    {
        var runner = new AiWorkflowRunner(
            Options.Create(new AiOrchestrationOptions { MaxConcurrentNodes = 1 }),
            AiNodeHandlerSet.CreateDefault(),
            TimeProvider.System, NullLogger<AiNodeExecutionContext>.Instance,
            Substitute.For<MudAdmin.Modules.AiOrchestration.Application.Ports.IAiWorkflowRunStore>());

        var request = new AiWorkflowRunRequest(7, "run-key", "chat", 1, 2, "session-1", 42, "tester",
            "hi", null, [], new AiAgentKnowledgeConfig(), 100, BudgetTokens: 0);

        return await runner.ExecuteAsync(workflow, request,
            AiEventRecordingPorts.Wrap(CreatePorts(), sink ?? new FakeSink()));
    }

    private static AiWorkflowRunRecorder CreateRecorder(FakeEventStore store)
    {
        var checkpoints = Substitute.For<IAiWorkflowCheckpointStore>();
        var runs = Substitute.For<IAiWorkflowRunStore>();
        return new AiWorkflowRunRecorder(checkpoints, runs, store, TimeProvider.System,
            NullLogger<AiWorkflowRunRecorder>.Instance, runId: 7, leaseSeconds: 120);
    }

    private static AiCompiledWorkflow Build(AiWorkflowNode[] nodes, AiWorkflowEdge[] edges)
        => _compiler.BuildExecutable(
            new AiWorkflowDsl(AiWorkflowDsl.SupportedSchemaVersion, nodes, edges));

    private static AiNodePorts CreatePorts()
    {
        var model = Substitute.For<IAiNodeModelInvoker>();
        model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeModelResult("模型回答", null, 10, 5, "model-b", null, BudgetExceeded: false));

        var agent = Substitute.For<IAiNodeAgentRunner>();
        var tool = Substitute.For<IAiToolInvoker>();
        tool.InvokeAsync(Arg.Any<AiToolInvokeRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiToolInvokeResult("{\"hits\":3}"));

        var retrieval = Substitute.For<IKnowledgeRetriever>();

        var quota = Substitute.For<IAiNodeQuotaPort>();
        quota.ReserveAsync(Arg.Any<AiNodeQuotaRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeQuotaLease("lease-1", "model-a", 16));

        var mask = Substitute.For<IAiNodeContentMaskPort>();
        mask.MaskAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<string>()));

        return new AiNodePorts(model, agent, tool, retrieval, quota, mask);
    }

    private sealed class FakeSink : IAiExecutionEventSink
    {
        public List<AiModelCallEvent> Models { get; } = [];

        public List<AiToolCallEvent> Tools { get; } = [];

        public ValueTask ModelCalledAsync(AiModelCallEvent model, CancellationToken ct = default)
        {
            Models.Add(model);
            return ValueTask.CompletedTask;
        }

        public ValueTask ToolInvokedAsync(AiToolCallEvent tool, CancellationToken ct = default)
        {
            Tools.Add(tool);
            return ValueTask.CompletedTask;
        }

        public List<AiProposalConfirmedEvent> Proposals { get; } = [];

        public ValueTask ProposalConfirmedAsync(AiProposalConfirmedEvent proposal, CancellationToken ct = default)
        {
            Proposals.Add(proposal);
            return ValueTask.CompletedTask;
        }
    }
    private sealed class FakeEventStore : IExecutionEventStore
    {
        public List<AiExecutionEventWrite> Writes { get; } = [];

        private long _seq;

        public Task<long> AppendAsync(AiExecutionEventWrite write, CancellationToken ct = default)
        {
            Writes.Add(write);
            return Task.FromResult(++_seq);
        }

        public Task<IReadOnlyList<AiExecutionEventRow>> ListByRunAsync(long runId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AiExecutionEventRow>>([]);

        public Task<IReadOnlyList<AiExecutionEventRow>> ListByRunAfterAsync(long runId, long afterSeq,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AiExecutionEventRow>>([]);
    }

    private static JsonElement JsonElementParse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static AiWorkflowNode[] N(params AiWorkflowNode[] nodes) => nodes;

    private static AiWorkflowEdge[] E(params AiWorkflowEdge[] edges) => edges;

    private static AiWorkflowNode Begin(string id) => new(id, AiNodeTypes.Begin, $"{id}-开始");

    private static AiWorkflowNode Llm(string id, string parameters) =>
        new(id, AiNodeTypes.Llm, $"{id}-大模型", JsonElementParse(parameters));

    private static AiWorkflowNode Tool(string id, string parameters) =>
        new(id, AiNodeTypes.Tool, $"{id}-工具", JsonElementParse(parameters));

    private static AiWorkflowNode Message(string id, string parameters) =>
        new(id, AiNodeTypes.Message, $"{id}-消息", JsonElementParse(parameters));

    private static AiWorkflowEdge Seq(string from, string to) => new(from, to, AiEdgeKinds.Sequential);
}
