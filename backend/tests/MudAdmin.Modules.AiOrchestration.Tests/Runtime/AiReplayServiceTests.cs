using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.Modules.AiOrchestration.Runtime.Replay;
using NSubstitute;

namespace MudAdmin.Modules.AiOrchestration.Tests.Runtime;

/// <summary>
/// 回放服务用例：冻结画布重建（含分支门剪枝）、两次运行 diff、
/// 以及模型替换/工具结果注入端口的隔离性。
/// </summary>
public class AiReplayServiceTests
{
    private static readonly AiWorkflowCompiler _compiler = AiWorkflowCompilerForTest.Create();

    [Fact]
    public void 冻结画布应重建节点输出与完成集合()
    {
        var workflow = LinearWorkflow();
        var rows = new List<AiExecutionEventRow>
        {
            Row(1, AiExecutionEventTypes.NodeFinished, "b", """{"nodeId":"b","content":""}"""),
            Row(2, AiExecutionEventTypes.NodeFinished, "m",
                """{"nodeId":"m","content":"回答","modelKey":"model-b","inputTokens":3,"outputTokens":4}"""),
        };

        var canvas = new AiReplayStateBuilder().BuildFrozen(workflow, rows, throughSeq: 2);

        Assert.Equal("回答", canvas.Outputs["m"].Content);
        Assert.Equal("model-b", canvas.Outputs["m"].ModelKey);
        Assert.Contains("b", canvas.CompletedNodes);
        Assert.Contains("m", canvas.CompletedNodes);
    }

    [Fact]
    public void 冻结画布应按分支门命中结果剪枝落选分支()
    {
        var workflow = GateWorkflow();
        var rows = new List<AiExecutionEventRow>
        {
            Row(1, AiExecutionEventTypes.NodeFinished, "b", """{"nodeId":"b","content":""}"""),
            Row(2, AiExecutionEventTypes.NodeFinished, "g",
                """{"nodeId":"g","content":"d1","nextNodeId":"d1"}"""),
        };

        var canvas = new AiReplayStateBuilder().BuildFrozen(workflow, rows, throughSeq: 2);

        Assert.DoesNotContain("d1", canvas.SkippedNodes);
        Assert.Contains("d2", canvas.SkippedNodes);
    }

    [Fact]
    public async Task 两次运行diff应识别正文变更与路由变更()
    {
        var store = new FakeEventStore();
        store.Seed(10, Row(1, AiExecutionEventTypes.NodeFinished, "m", """{"nodeId":"m","content":"旧回答"}"""));
        store.Seed(20, Row(1, AiExecutionEventTypes.NodeFinished, "m", """{"nodeId":"m","content":"新回答"}"""));

        var report = await new AiReplayService(store, new AiReplayStateBuilder()).DiffAsync(10, 20);

        var diff = Assert.Single(report.Differences);
        Assert.Equal("m", diff.NodeId);
        Assert.Equal("旧回答", diff.LeftContent);
        Assert.Equal("新回答", diff.RightContent);
        Assert.True(diff.ContentChanged);
        Assert.False(diff.RouteChanged);
        Assert.Equal(0, report.EqualNodes);
    }

    [Fact]
    public async Task 两次运行diff应识别分支路由漂移()
    {
        var store = new FakeEventStore();
        store.Seed(10, Row(1, AiExecutionEventTypes.NodeFinished, "g",
            """{"nodeId":"g","content":"d1","nextNodeId":"d1"}"""));
        store.Seed(20, Row(1, AiExecutionEventTypes.NodeFinished, "g",
            """{"nodeId":"g","content":"d2","nextNodeId":"d2"}"""));

        var report = await new AiReplayService(store, new AiReplayStateBuilder()).DiffAsync(10, 20);

        var diff = Assert.Single(report.Differences);
        Assert.True(diff.RouteChanged);
        Assert.True(diff.ContentChanged);
    }

    [Fact]
    public async Task 两次运行diff应识别工具序列与错误码漂移()
    {
        var store = new FakeEventStore();
        store.Seed(10,
            Row(1, AiExecutionEventTypes.ToolInvoke, "t", """{"nodeId":"t","toolName":"search_a"}"""),
            Row(2, AiExecutionEventTypes.NodeFinished, "t", """{"nodeId":"t","content":"相同"}"""),
            Row(3, AiExecutionEventTypes.Error, "m", """{"nodeId":"m","code":"NODE_TIMEOUT"}"""));
        store.Seed(20,
            Row(1, AiExecutionEventTypes.ToolInvoke, "t", """{"nodeId":"t","toolName":"search_b"}"""),
            Row(2, AiExecutionEventTypes.NodeFinished, "t", """{"nodeId":"t","content":"相同"}"""),
            Row(3, AiExecutionEventTypes.Error, "m", """{"nodeId":"m","code":"NODE_FAILED"}"""));

        var report = await new AiReplayService(store, new AiReplayStateBuilder()).DiffAsync(10, 20);

        Assert.Equal(2, report.Differences.Count);
        Assert.Equal(0, report.EqualNodes);
        var toolDiff = Assert.Single(report.Differences, static item => item.NodeId == "t");
        Assert.True(toolDiff.ToolSequenceDiff);
        Assert.False(toolDiff.ContentChanged);
        var errorDiff = Assert.Single(report.Differences, static item => item.NodeId == "m");
        Assert.Equal("NODE_TIMEOUT", errorDiff.ErrorCodeLeft);
        Assert.Equal("NODE_FAILED", errorDiff.ErrorCodeRight);
    }

    [Fact]
    public async Task live回放端口应替换模型键并透传真实工具与引用绑定()
    {
        var model = Substitute.For<IAiNodeModelInvoker>();
        model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeModelResult("ok", null, 1, 1, "model-x", null, BudgetExceeded: false));
        var tool = Substitute.For<IAiToolInvoker>();
        var binder = Substitute.For<IAiCitationBinder>();

        var ports = AiReplayPorts.WrapLive(CreatePorts(model, tool) with { CitationBinder = binder }, "model-replay");

        var modelRequest = new AiNodeModelRequest(Call("t"), "model-a", "sys",
            [], null, null, 100);
        await ports.Model.InvokeAsync(modelRequest);

        await model.Received(1).InvokeAsync(Arg.Is<AiNodeModelRequest>(request => request.ModelKey == "model-replay"),
            Arg.Any<CancellationToken>());

        var toolResult = await ports.Tool.InvokeAsync(new AiToolInvokeRequest(Call("t"), "search_doc", "{}"));
        Assert.Equal("{}", toolResult.Content);
        await tool.Received(1).InvokeAsync(Arg.Any<AiToolInvokeRequest>(), Arg.Any<CancellationToken>());
        Assert.Same(binder, ports.CitationBinder);
    }

    [Fact]
    public async Task recorded回放端口应只读内存索引并在缺失截断或工具漂移时抛错()
    {
        var model = Substitute.For<IAiNodeModelInvoker>();
        var tool = Substitute.For<IAiToolInvoker>();
        var records = new[]
        {
            new AiReplayRecordedCall("t", AiReplayCallKinds.Tool, 0, "search_doc", null, """{"hits":9}"""),
            new AiReplayRecordedCall("m", AiReplayCallKinds.Model, 0, null, "model-a", "录制回答"),
            new AiReplayRecordedCall("tr", AiReplayCallKinds.Tool, 0, "search_doc", null, "部分", Truncated: true)
        };

        var ports = AiReplayPorts.WrapRecorded(CreatePorts(model, tool), records);

        var first = await ports.Tool.InvokeAsync(new AiToolInvokeRequest(Call("t"), "search_doc", "{}"));
        Assert.Equal("""{"hits":9}""", first.Content);
        await Assert.ThrowsAsync<AiReplayRecordMissingException>(() =>
            ports.Tool.InvokeAsync(new AiToolInvokeRequest(Call("t"), "other_tool", "{}")));
        await Assert.ThrowsAsync<AiReplayRecordMissingException>(() =>
            ports.Tool.InvokeAsync(new AiToolInvokeRequest(Call("t"), "search_doc", "{}")));
        await Assert.ThrowsAsync<AiReplayRecordMissingException>(() =>
            ports.Tool.InvokeAsync(new AiToolInvokeRequest(Call("tr"), "search_doc", "{}")));

        var modelResult = await ports.Model.InvokeAsync(new AiNodeModelRequest(Call("m"), "model-b", "sys",
            [], null, null, 100));
        Assert.Equal("录制回答", modelResult.Content);

        await tool.DidNotReceiveWithAnyArgs().InvokeAsync(default!, default);
        await model.DidNotReceiveWithAnyArgs().InvokeAsync(default!, default);
    }

    private static AiNodeCallContext Call(string nodeId) =>
        new(7, "run-key", 1, 2, "session-1", nodeId, AiNodeTypes.Llm, "chat");

    private static AiNodePorts CreatePorts(IAiNodeModelInvoker? model = null, IAiToolInvoker? tool = null)
    {
        model ??= Substitute.For<IAiNodeModelInvoker>();
        tool ??= Substitute.For<IAiToolInvoker>();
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

    private static AiCompiledWorkflow LinearWorkflow()
        => Build(
            N(Begin("b"), Llm("m", """{"modelKey":"model-a","systemInstruction":"你是助手"}""")),
            E(Seq("b", "m")));

    private static AiCompiledWorkflow GateWorkflow()
        => Build(
            N(Begin("b"), Switch("g", """{"source":"{{who}}"}"""),
                Message("d1", """{"template":"一","terminal":true}"""),
                Message("d2", """{"template":"二","terminal":true}""")),
            E(Seq("b", "g"), Branch("g", "d1", "eq \"a\""), Branch("g", "d2", null)),
            Variables(("who", "string")));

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

    private static AiExecutionEventRow Row(long seq, string eventType, string nodeId, string payloadJson)
        => new(0, seq, null, eventType, nodeId, payloadJson, DateTime.UnixEpoch);

    private static JsonElement JsonElementParse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static AiWorkflowNode[] N(params AiWorkflowNode[] nodes) => nodes;

    private static AiWorkflowEdge[] E(params AiWorkflowEdge[] edges) => edges;

    private static (string Name, string Type)[] Variables(params (string Name, string Type)[] variables)
        => variables;

    private static AiWorkflowNode Begin(string id) => new(id, AiNodeTypes.Begin, $"{id}-开始");

    private static AiWorkflowNode Llm(string id, string parameters) =>
        new(id, AiNodeTypes.Llm, $"{id}-大模型", JsonElementParse(parameters));

    private static AiWorkflowNode Switch(string id, string parameters) =>
        new(id, AiNodeTypes.Switch, $"{id}-等值分支", JsonElementParse(parameters));

    private static AiWorkflowNode Message(string id, string parameters) =>
        new(id, AiNodeTypes.Message, $"{id}-消息", JsonElementParse(parameters));

    private static AiWorkflowEdge Seq(string from, string to) => new(from, to, AiEdgeKinds.Sequential);

    private static AiWorkflowEdge Branch(string from, string to, string? condition) =>
        new(from, to, AiEdgeKinds.Branch, condition);

    private sealed class FakeEventStore : IExecutionEventStore
    {
        private readonly Dictionary<long, List<AiExecutionEventRow>> _byRun = new();

        public void Seed(long runId, params AiExecutionEventRow[] rows)
            => _byRun[runId] = rows.ToList();

        public Task<long> AppendAsync(AiExecutionEventWrite write, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<AiExecutionEventRow>> ListByRunAsync(long runId, CancellationToken ct = default)
            => Task.FromResult(_byRun.TryGetValue(runId, out var rows)
                ? rows.OrderBy(static row => row.Seq).ToList()
                : (IReadOnlyList<AiExecutionEventRow>)[]);

        public Task<IReadOnlyList<AiExecutionEventRow>> ListByRunAfterAsync(long runId, long afterSeq,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AiExecutionEventRow>>([]);
    }
}
