using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components;
using MudAdmin.Modules.AiOrchestration.Components.Nodes;
using MudAdmin.Modules.AiOrchestration.Runtime;
using NSubstitute;

namespace MudAdmin.Modules.AiOrchestration.Tests.Runtime;

/// <summary>
/// 子图宏与分支门运行期行为测试（S3b）：Switch/Categorize/Scored 选路语义与零命中策略、
/// Loop 迭代/继续条件/上限收敛、Parallel 保序与限流、itemsTemplate 非法收敛、宏内挂起续跑。
/// 端口全部以 NSubstitute 隔离，不触达真实模型/工具/存储。
/// </summary>
public sealed class AiWorkflowMacroRunnerTests
{
    private static readonly AiWorkflowCompiler _compiler = AiWorkflowCompilerForTest.Create();

    [Fact]
    public async Task Switch_等值命中应按声明顺序互斥路由()
    {
        var workflow = Build(
            N(Begin("b"), Switch("s", """{"source":"{{who}}"}"""),
                Message("d1", """{"template":"一","terminal":true}"""),
                Message("d2", """{"template":"二","terminal":true}"""),
                Message("d3", """{"template":"三","terminal":true}""")),
            E(Seq("b", "s"), Branch("s", "d1", "eq \"a\""), Branch("s", "d2", "eq \"b\""),
                Branch("s", "d3", null)),
            Variables(("who", "string", "a")));

        var result = await RunAsync(workflow);

        Assert.True(result.Status == AiWorkflowRunStatuses.Succeeded,
            $"status={result.Status} code={result.ErrorCode}");
        Assert.True(result.Canvas.Outputs.ContainsKey("d1"));
        Assert.False(result.Canvas.Outputs.ContainsKey("d2"));
        Assert.False(result.Canvas.Outputs.ContainsKey("d3"));
        Assert.Equal("一", result.Canvas.FinalOutput?.Content);
    }

    [Fact]
    public async Task Switch_零命中应走无条件默认边()
    {
        var workflow = Build(
            N(Begin("b"), Switch("s", """{"source":"{{who}}"}"""),
                Message("d1", """{"template":"一","terminal":true}"""),
                Message("d3", """{"template":"三","terminal":true}""")),
            E(Seq("b", "s"), Branch("s", "d1", "eq \"a\""), Branch("s", "d3", null)),
            Variables(("who", "string", "z")));

        var result = await RunAsync(workflow);

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        Assert.False(result.Canvas.Outputs.ContainsKey("d1"));
        Assert.True(result.Canvas.Outputs.ContainsKey("d3"));
    }

    [Fact]
    public async Task Switch_零命中且_failOnNoMatch_为假应剪枝后继()
    {
        var workflow = Build(
            N(Begin("b"), Switch("s", """{"source":"{{who}}","failOnNoMatch":false}"""),
                Message("d1", """{"template":"一"}"""),
                Message("d2", """{"template":"二"}""")),
            E(Seq("b", "s"), Branch("s", "d1", "eq \"a\""), Branch("s", "d2", "eq \"b\"")),
            Variables(("who", "string", "z")));

        var result = await RunAsync(workflow);

        // 剪枝后无可执行后继、也无终态输出：按「未产出终态」收敛，而不是伪造成功。
        Assert.Equal(AiWorkflowRunStatuses.Failed, result.Status);
        Assert.Equal(AiOrchestrationRunCodes.NoTerminalReached, result.ErrorCode);
        Assert.False(result.Canvas.Outputs.ContainsKey("d1"));
        Assert.False(result.Canvas.Outputs.ContainsKey("d2"));
    }

    [Fact]
    public async Task Switch_零命中且_failOnNoMatch_为真应以_CONDITION_NO_MATCH_失败()
    {
        var workflow = Build(
            N(Begin("b"), Switch("s", """{"source":"{{who}}","failOnNoMatch":true}"""),
                Message("d1", """{"template":"一"}"""),
                Message("d2", """{"template":"二"}""")),
            E(Seq("b", "s"), Branch("s", "d1", "eq \"a\""), Branch("s", "d2", "eq \"b\"")),
            Variables(("who", "string", "z")));

        var result = await RunAsync(workflow);

        Assert.Equal(AiWorkflowRunStatuses.Failed, result.Status);
        Assert.Equal(AiOrchestrationRunCodes.ConditionNoMatch, result.ErrorCode);
        Assert.Contains(result.Canvas.FailedNodes,
            node => node.NodeId == "s" && node.Code == AiOrchestrationRunCodes.ConditionNoMatch);
    }

    [Fact]
    public async Task Categorize_关键字匹配应忽略大小写()
    {
        var workflow = Build(
            N(Begin("b"), Categorize("g", """{"text":"{{content}}"}"""),
                Message("d1", """{"template":"命中","terminal":true}"""),
                Message("d2", """{"template":"默认","terminal":true}""")),
            E(Seq("b", "g"), Branch("g", "d1", "kw world"), Branch("g", "d2", null)),
            Variables(("content", "string", "Hello WORLD")));

        var result = await RunAsync(workflow);

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        Assert.True(result.Canvas.Outputs.ContainsKey("d1"));
        Assert.False(result.Canvas.Outputs.ContainsKey("d2"));
    }

    [Theory]
    [InlineData(90, true)]
    [InlineData(100, false)]
    [InlineData(89, false)]
    public async Task 评分分档应按左闭右开边界命中(int score, bool expectHigh)
    {
        var workflow = Build(
            N(Begin("b"), Scored("r", """{"score":"{{score}}"}"""),
                Message("d1", """{"template":"高分","terminal":true}"""),
                Message("d2", """{"template":"默认","terminal":true}""")),
            E(Seq("b", "r"), Branch("r", "d1", "band 90..100"), Branch("r", "d2", null)),
            Variables(("score", "number", score)));

        var result = await RunAsync(workflow);

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        Assert.Equal(expectHigh, result.Canvas.Outputs.ContainsKey("d1"));
        Assert.Equal(!expectHigh, result.Canvas.Outputs.ContainsKey("d2"));
    }

    [Fact]
    public async Task Loop_iterations_应按次数执行并输出摘要()
    {
        var workflow = Build(
            N(Begin("b"), Loop("l", """{"iterations":3}"""),
                Child("c1", AiNodeTypes.Message, "l", """{"template":"第{{index}}轮"}"""),
                Child("c2", AiNodeTypes.Message, "l", """{"template":"ok"}"""),
                Message("m", """{"template":"完成","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m"), Seq("c1", "c2")));

        var result = await RunAsync(workflow);

        Assert.True(result.Status == AiWorkflowRunStatuses.Succeeded,
            $"status={result.Status} code={result.ErrorCode}");
        Assert.Equal("第2轮", result.Canvas.Outputs["c1"].Content);
        using var summary = JsonDocument.Parse(result.Canvas.Outputs["l"].Content);
        Assert.Equal(3, summary.RootElement.GetProperty("iterations").GetInt32());
        Assert.False(summary.RootElement.GetProperty("truncated").GetBoolean());
        string[] expected = ["ok", "ok", "ok"];
        Assert.Equal(expected,
            summary.RootElement.GetProperty("results").EnumerateArray().Select(static item => item.GetString()!)
                .ToArray());
    }

    [Fact]
    public async Task Loop_itemsTemplate_应向子图注入_item_与_index()
    {
        var workflow = Build(
            N(Begin("b"), Loop("l", """{"itemsTemplate":"[\"x\",\"y\"]"}"""),
                Child("c1", AiNodeTypes.Message, "l", """{"template":"go"}"""),
                Child("c2", AiNodeTypes.Message, "l", """{"template":"{{item}}#{{index}}"}"""),
                Message("m", """{"template":"完成","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m"), Seq("c1", "c2")));

        var result = await RunAsync(workflow);

        Assert.True(result.Status == AiWorkflowRunStatuses.Succeeded,
            $"status={result.Status} code={result.ErrorCode}");
        using var summary = JsonDocument.Parse(result.Canvas.Outputs["l"].Content);
        Assert.Equal(2, summary.RootElement.GetProperty("iterations").GetInt32());
        string[] expected = ["x#0", "y#1"];
        Assert.Equal(expected,
            summary.RootElement.GetProperty("results").EnumerateArray().Select(static item => item.GetString()!)
                .ToArray());
    }

    [Fact]
    public async Task Loop_达到_maxIterations_应收敛_NeedsAttention_并保留部分结果()
    {
        var workflow = Build(
            N(Begin("b"), Loop("l", """{"while":"1 == 1","maxIterations":2}"""),
                Child("c1", AiNodeTypes.Message, "l", """{"template":"r{{index}}"}"""),
                Child("c2", AiNodeTypes.Message, "l", """{"template":"done"}"""),
                Message("m", """{"template":"完成","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m"), Seq("c1", "c2")));

        var result = await RunAsync(workflow);

        // 有界截断不得抛错：登记原因、保留已完成轮的变量/输出，状态收敛为 NeedsAttention。
        Assert.Equal(AiWorkflowRunStatuses.NeedsAttention, result.Status);
        Assert.Equal(AiOrchestrationRunCodes.LoopMaxIterations, result.ErrorCode);
        Assert.Contains(result.Canvas.FailedNodes,
            node => node.NodeId == "l" && node.Code == AiOrchestrationRunCodes.LoopMaxIterations);
        using var summary = JsonDocument.Parse(result.Canvas.Outputs["l"].Content);
        Assert.Equal(2, summary.RootElement.GetProperty("iterations").GetInt32());
        Assert.True(summary.RootElement.GetProperty("truncated").GetBoolean());
        string[] expected = ["done", "done"];
        Assert.Equal(expected,
            summary.RootElement.GetProperty("results").EnumerateArray().Select(static item => item.GetString()!)
                .ToArray());
    }

    [Fact]
    public async Task Parallel_应按输入索引严格保序合并()
    {
        var workflow = Build(
            N(Begin("b"), Parallel("p", """{"itemsTemplate":"[\"a\",\"b\",\"c\"]"}"""),
                Child("c1", AiNodeTypes.Message, "p", """{"template":"go"}"""),
                Child("c2", AiNodeTypes.Message, "p", """{"template":"{{item}}"}"""),
                Message("m", """{"template":"完成","terminal":true}""")),
            E(Seq("b", "p"), Seq("p", "m"), Seq("c1", "c2")));

        var result = await RunAsync(workflow, concurrency: 3);

        Assert.True(result.Status == AiWorkflowRunStatuses.Succeeded,
            $"status={result.Status} code={result.ErrorCode}");
        Assert.Equal("c", result.Canvas.Outputs["c2"].Content);
        using var summary = JsonDocument.Parse(result.Canvas.Outputs["p"].Content);
        Assert.Equal(3, summary.RootElement.GetProperty("count").GetInt32());
        string[] expected = ["a", "b", "c"];
        Assert.Equal(expected,
            summary.RootElement.GetProperty("results").EnumerateArray().Select(static item => item.GetString()!)
                .ToArray());
    }

    [Fact]
    public async Task Parallel_maxConcurrency_应限制子图并发峰值()
    {
        var workflow = Build(
            N(Begin("b"), Parallel("p", """{"itemsTemplate":"[\"a\",\"b\",\"c\",\"d\"]","maxConcurrency":2}"""),
                Child("c1", AiNodeTypes.Llm, "p", """{"modelKey":"k","systemInstruction":"s"}"""),
                Child("c2", AiNodeTypes.Message, "p", """{"template":"ok"}"""),
                Message("m", """{"template":"完成","terminal":true}""")),
            E(Seq("b", "p"), Seq("p", "m"), Seq("c1", "c2")));

        var ports = CreatePorts();
        var model = Substitute.For<IAiNodeModelInvoker>();
        var gate = new object();
        var current = 0;
        var peak = 0;
        model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                var now = Interlocked.Increment(ref current);
                lock (gate)
                {
                    if (now > peak)
                    {
                        peak = now;
                    }
                }

                return ProbeAsync();
            });

        async Task<AiNodeModelResult> ProbeAsync()
        {
            await Task.Delay(60);
            Interlocked.Decrement(ref current);
            return new AiNodeModelResult("模型回答", "推理", 10, 5, "model-a", null, BudgetExceeded: false);
        }

        ports = ports with { Model = model };
        var result = await RunAsync(workflow, ports, concurrency: 2);

        Assert.True(result.Status == AiWorkflowRunStatuses.Succeeded,
            $"status={result.Status} code={result.ErrorCode}");
        Assert.Equal(2, peak);
        using var summary = JsonDocument.Parse(result.Canvas.Outputs["p"].Content);
        Assert.Equal(4, summary.RootElement.GetProperty("count").GetInt32());
        string[] expected = ["ok", "ok", "ok", "ok"];
        Assert.Equal(expected,
            summary.RootElement.GetProperty("results").EnumerateArray().Select(static item => item.GetString()!)
                .ToArray());
    }

    [Fact]
    public async Task Parallel_itemsTemplate_非数组应收敛_MACRO_ITEMS_INVALID()
    {
        var workflow = Build(
            N(Begin("b"), Parallel("p", """{"itemsTemplate":"{{items}}"}"""),
                Child("c1", AiNodeTypes.Message, "p", """{"template":"a"}"""),
                Child("c2", AiNodeTypes.Message, "p", """{"template":"b"}"""),
                Message("m", """{"template":"完成","terminal":true}""")),
            E(Seq("b", "p"), Seq("p", "m"), Seq("c1", "c2")),
            new Dictionary<string, AiWorkflowVariable>
            {
                ["items"] = new("json", JsonElementParse("\"oops\"")),
            });

        var result = await RunAsync(workflow);

        Assert.Equal(AiWorkflowRunStatuses.Failed, result.Status);
        Assert.Equal(AiOrchestrationRunCodes.MacroItemsInvalid, result.ErrorCode);
        Assert.Contains(result.Canvas.FailedNodes,
            node => node.NodeId == "p" && node.Code == AiOrchestrationRunCodes.MacroItemsInvalid);
    }

    [Fact]
    public async Task 宏内人工挂起应可经宏节点检查点续跑完成()
    {
        var workflow = Build(
            N(Begin("b"), Loop("l", """{"iterations":1}"""),
                Child("c1", AiNodeTypes.Message, "l", """{"template":"步骤"}"""),
                Child("f", AiNodeTypes.UserFillUp, "l",
                    """{"formTitle":"补充信息","requiredFields":["email"]}"""),
                Message("m", """{"template":"完成：{{f.content}}","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m"), Seq("c1", "f")));

        var first = await RunAsync(workflow);

        Assert.Equal(AiWorkflowRunStatuses.WaitingForUser, first.Status);
        Assert.NotNull(first.Suspend);
        Assert.Equal("f", first.Suspend!.NodeId);
        Assert.True(first.Canvas.Outputs.ContainsKey("c1"));

        var restored = AiCanvasState.Restore(first.Canvas.ToJson());
        var resume = new AiWorkflowRunResume("l", JsonElementParse("""{"email":"a@b.c"}"""), restored);
        var second = await CreateRunner(concurrency: 1).ExecuteAsync(workflow, CreateRequest(), CreatePorts(), resume);

        Assert.True(second.Status == AiWorkflowRunStatuses.Succeeded,
            $"status={second.Status} code={second.ErrorCode}");
        Assert.NotNull(second.Canvas.FinalOutput);
        Assert.Contains("已提交", second.Canvas.FinalOutput!.Content);
        Assert.Equal("a@b.c", second.Canvas.GetVariable("fillup:f:email")?.ToString());
    }

    [Fact]
    public async Task Loop_续跑应跳过本轮已完成子节点且不重复执行已挂起工具()
    {
        var action = new AiPendingAction(9, "确认执行", "approval", "第三轮待确认",
            ActionKind: "approval", DetailsJson: null, ToolKey: "job");
        var ports = CreatePorts();
        var invokes = 0;
        ports.Tool.InvokeAsync(Arg.Any<AiToolInvokeRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                invokes++;
                return call.Arg<AiToolInvokeRequest>().ArgumentsJson.Contains('2')
                    ? new AiToolInvokeResult("pending", action)
                    : new AiToolInvokeResult($"完成{call.Arg<AiToolInvokeRequest>().ArgumentsJson}");
            });

        var workflow = Build(
            N(Begin("b"), Loop("l", """{"iterations":3}"""),
                Child("c1", AiNodeTypes.Message, "l", """{"template":"第{{index}}轮"}"""),
                Child("t", AiNodeTypes.Tool, "l",
                    """{"toolName":"job","argumentsTemplate":"{\"round\":{{index}}}"}"""),
                Message("m", """{"template":"完成：{{t.content}}","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m"), Seq("c1", "t")));

        var first = await RunAsync(workflow, ports);
        Assert.Equal(AiWorkflowRunStatuses.WaitingForUser, first.Status);
        Assert.Equal("t", first.Suspend!.NodeId);
        Assert.True(first.Canvas.Outputs.ContainsKey("c1"));
        Assert.Equal(3, invokes);

        var resumePorts = CreatePorts();
        resumePorts.Tool.ConfirmAsync(9, Arg.Any<AiNodeCallContext>(), Arg.Any<CancellationToken>())
            .Returns(new AiToolInvokeResult("已执行"));
        var restored = AiCanvasState.Restore(first.Canvas.ToJson());
        var resume = new AiWorkflowRunResume("l", JsonElementParse("""{"confirmed":true}"""), restored);
        var second = await CreateRunner(concurrency: 1).ExecuteAsync(workflow, CreateRequest(), resumePorts, resume);

        Assert.True(second.Status == AiWorkflowRunStatuses.Succeeded,
            $"status={second.Status} code={second.ErrorCode} failed={string.Join(';', second.Canvas.FailedNodes.Select(static node => $"{node.NodeId}:{node.Code}"))}");
        Assert.Equal(3, invokes);
        await resumePorts.Tool.Received(1).ConfirmAsync(9, Arg.Any<AiNodeCallContext>(), Arg.Any<CancellationToken>());
        Assert.Equal("已执行", second.Canvas.Outputs["t"].Content);
        using var summary = JsonDocument.Parse(second.Canvas.Outputs["l"].Content);
        Assert.Equal(3, summary.RootElement.GetProperty("iterations").GetInt32());
        Assert.Equal(3, summary.RootElement.GetProperty("results").GetArrayLength());
        Assert.Equal("已执行", summary.RootElement.GetProperty("results")[2].GetString());
    }

    [Fact]
    public async Task 宏内_failFast_为假应记录失败并继续执行其余条目()
    {
        var ports = CreatePorts();
        ports.Tool.InvokeAsync(Arg.Any<AiToolInvokeRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => call.Arg<AiToolInvokeRequest>().ArgumentsJson.Contains("bad")
                ? throw new InvalidOperationException("boom")
                : new AiToolInvokeResult("{}"));

        var workflow = Build(
            N(Begin("b"), Parallel("p", """{"itemsTemplate":"[\"ok\",\"bad\"]","failFast":false}"""),
                Child("c1", AiNodeTypes.Tool, "p", """{"toolName":"job","argumentsTemplate":"{{item}}"}"""),
                Child("c2", AiNodeTypes.Message, "p", """{"template":"ok"}"""),
                Message("m", """{"template":"完成","terminal":true}""")),
            E(Seq("b", "p"), Seq("p", "m"), Seq("c1", "c2")));

        var result = await RunAsync(workflow, ports, concurrency: 1);

        Assert.Equal(AiWorkflowRunStatuses.Failed, result.Status);
        Assert.Contains(result.Canvas.FailedNodes,
            node => node.NodeId == "c1" && node.Code == AiOrchestrationRunCodes.NodeFailed);
        await ports.Tool.Received(2).InvokeAsync(Arg.Any<AiToolInvokeRequest>(), Arg.Any<CancellationToken>());
        using var summary = JsonDocument.Parse(result.Canvas.Outputs["p"].Content);
        Assert.Equal(2, summary.RootElement.GetProperty("count").GetInt32());
        Assert.Equal("ok", summary.RootElement.GetProperty("results")[0].GetString());
        // 失败项没有产出：结果占位保持空串，不影响其余条目与摘要条数。
        Assert.Equal(string.Empty, summary.RootElement.GetProperty("results")[1].GetString());
    }

    [Fact]
    public async Task 宏子图模型用量应按输出对落账不重复累计()
    {
        var workflow = Build(
            N(Begin("b"), Loop("l", """{"iterations":1}"""),
                Child("c1", AiNodeTypes.Llm, "l", """{"modelKey":"k","systemInstruction":"s"}"""),
                Child("c2", AiNodeTypes.Message, "l", """{"template":"{{c1.content}}"}"""),
                Message("m", """{"template":"{{l.content}}","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m"), Seq("c1", "c2")));

        var result = await RunAsync(workflow, CreatePorts());

        Assert.True(result.Status == AiWorkflowRunStatuses.Succeeded,
            $"status={result.Status} code={result.ErrorCode}");
        // 一次模型调用 10/5：宏内合并与顶层合并都只按输出对入账，不得叠加分支增量
        Assert.Equal(10, result.Canvas.InputTokens);
        Assert.Equal(5, result.Canvas.OutputTokens);
    }

    private static async Task<AiWorkflowRunResult> RunAsync(
        AiCompiledWorkflow workflow,
        AiNodePorts? ports = null,
        IAiRunObserver? observer = null,
        int budgetNodes = 100,
        int concurrency = 1)
    {
        var runner = CreateRunner(concurrency);
        return await runner.ExecuteAsync(workflow, CreateRequest(budgetNodes), ports ?? CreatePorts(), observer: observer);
    }

    private static AiWorkflowRunner CreateRunner(int concurrency)
        => new(
            Options.Create(new AiOrchestrationOptions { MaxConcurrentNodes = concurrency }),
            AiNodeHandlerSet.CreateDefault(),
            TimeProvider.System, NullLogger<AiNodeExecutionContext>.Instance,
            Substitute.For<IAiWorkflowRunStore>());

    private static AiWorkflowRunRequest CreateRequest(int budgetNodes = 100)
        => new(7, "run-key", "chat", 1, 2, "session-1", 42, "tester",
            "hi", null, [], new AiAgentKnowledgeConfig(), budgetNodes, BudgetTokens: 0);

    private static AiCompiledWorkflow Build(
        AiWorkflowNode[] nodes,
        AiWorkflowEdge[] edges,
        IReadOnlyDictionary<string, AiWorkflowVariable>? variables = null)
        => _compiler.BuildExecutable(
            new AiWorkflowDsl(AiWorkflowDsl.SupportedSchemaVersion, nodes, edges, variables));

    private static AiNodePorts CreatePorts()
    {
        var model = Substitute.For<IAiNodeModelInvoker>();
        model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeModelResult("模型回答", "推理", 10, 5, "model-a", null, BudgetExceeded: false));

        var agent = Substitute.For<IAiNodeAgentRunner>();
        agent.RunAsync(Arg.Any<AiNodeAgentRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeAgentResult("智能体回答", null, 10, 5, 1, "model-a", null, null, false));

        var tool = Substitute.For<IAiToolInvoker>();
        tool.InvokeAsync(Arg.Any<AiToolInvokeRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiToolInvokeResult("{}"));

        var retrieval = Substitute.For<IKnowledgeRetriever>();
        retrieval.RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiKnowledgeRetrievalResult([], []));

        var quota = Substitute.For<IAiNodeQuotaPort>();
        quota.ReserveAsync(Arg.Any<AiNodeQuotaRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeQuotaLease("lease-1", "model-a", 16));
        quota.SnapshotAsync(Arg.Any<AiNodeCallContext>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeQuotaSnapshot(0, 0, 0));

        var mask = Substitute.For<IAiNodeContentMaskPort>();
        mask.MaskAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<string>()));
        mask.StartAsync(Arg.Any<CancellationToken>())
            .Returns(Substitute.For<IAiNodeStreamingMask>());

        return new AiNodePorts(model, agent, tool, retrieval, quota, mask);
    }

    private static JsonElement JsonElementParse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static AiWorkflowNode[] N(params AiWorkflowNode[] nodes) => nodes;

    private static AiWorkflowEdge[] E(params AiWorkflowEdge[] edges) => edges;

    private static AiWorkflowNode Begin(string id) => new(id, AiNodeTypes.Begin, $"{id}-开始");

    private static AiWorkflowNode Loop(string id, string parameters) =>
        new(id, AiNodeTypes.Loop, $"{id}-循环", Params(parameters));

    private static AiWorkflowNode Parallel(string id, string parameters) =>
        new(id, AiNodeTypes.Parallel, $"{id}-并行", Params(parameters));

    private static AiWorkflowNode Switch(string id, string parameters) =>
        new(id, AiNodeTypes.Switch, $"{id}-等值分支", Params(parameters));

    private static AiWorkflowNode Categorize(string id, string parameters) =>
        new(id, AiNodeTypes.Categorize, $"{id}-关键字分类", Params(parameters));

    private static AiWorkflowNode Scored(string id, string parameters) =>
        new(id, AiNodeTypes.Scored, $"{id}-评分分档", Params(parameters));

    private static AiWorkflowNode Llm(string id, string parameters) =>
        new(id, AiNodeTypes.Llm, $"{id}-大模型", Params(parameters));

    private static AiWorkflowNode Message(string id, string parameters) =>
        new(id, AiNodeTypes.Message, $"{id}-消息", Params(parameters));

    private static AiWorkflowNode Child(string id, string type, string parentId, string parameters) =>
        new(id, type, $"{id}-{type}", Params(parameters), ParentId: parentId);

    private static AiWorkflowEdge Seq(string from, string to) => new(from, to, AiEdgeKinds.Sequential);

    private static AiWorkflowEdge Branch(string from, string to, string? condition) =>
        new(from, to, AiEdgeKinds.Branch, condition);

    private static Dictionary<string, AiWorkflowVariable> Variables(params (string Name, string Type, string Value)[] items)
        => items.ToDictionary(item => item.Name,
            item => new AiWorkflowVariable(item.Type, JsonSerializer.SerializeToElement(item.Value)));

    private static Dictionary<string, AiWorkflowVariable> Variables(params (string Name, string Type, int Value)[] items)
        => items.ToDictionary(item => item.Name,
            item => new AiWorkflowVariable(item.Type,
                JsonElementParse(item.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))));

    private static JsonElement Params(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
