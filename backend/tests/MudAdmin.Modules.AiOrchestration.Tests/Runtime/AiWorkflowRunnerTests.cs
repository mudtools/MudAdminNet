using System.Text.Json;

using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components;
using MudAdmin.Modules.AiOrchestration.Components.Nodes;
using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.Modules.AiOrchestration.Tests;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MudAdmin.Modules.AiOrchestration.Tests.Runtime;

/// <summary>
/// DAG 执行器行为测试（FR-B.1/B.2/B.4）：线性推进、条件互斥路由、变量/模板渲染、
/// fan_out/fan_in 屏障与幂等、failFast 终止与负向剪枝、预算收敛、人工挂起与检查点往返。
/// 端口全部以 NSubstitute 隔离，不触达真实模型/工具/存储。
/// </summary>
public class AiWorkflowRunnerTests
{
    private static readonly AiWorkflowCompiler _compiler = AiWorkflowCompilerForTest.Create();

    [Fact]
    public async Task 线性图_应从_Begin_推进到终态消息()
    {
        var workflow = Build(
            N(Begin("b"), Message("m", """{"template":"你好","terminal":true}""")),
            E(Seq("b", "m")));

        var result = await RunAsync(workflow);

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        Assert.True(result.Succeeded);
        Assert.Null(result.ErrorCode);
        Assert.Equal(2, result.Canvas.UsedNodes);
        Assert.Equal("你好", result.Canvas.FinalOutput?.Content);
        Assert.Equal("hi", result.Canvas.GetVariable("sys:query")?.ToString());
    }

    [Fact]
    public async Task 条件命中分支_不应执行默认边()
    {
        var result = await RunConditionAsync(score: 91);

        Assert.True(result.Status == AiWorkflowRunStatuses.Succeeded,
            $"status={result.Status} code={result.ErrorCode} failed={string.Join(';', result.Canvas.FailedNodes.Select(static node => $"{node.NodeId}:{node.Code}:{node.Message}"))}");
        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        Assert.True(result.Canvas.Outputs.ContainsKey("d1"));
        Assert.False(result.Canvas.Outputs.ContainsKey("d2"));
    }

    [Fact]
    public async Task 条件未命中应走无条件默认边()
    {
        var result = await RunConditionAsync(score: 10);

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        Assert.False(result.Canvas.Outputs.ContainsKey("d1"));
        Assert.True(result.Canvas.Outputs.ContainsKey("d2"));
    }

    [Fact]
    public async Task 变量赋值后下游模板应按渲染结果输出()
    {
        var workflow = Build(
            N(Begin("b"),
                Variable("v", """{"assignments":[{"name":"who","valueTemplate":"{{sys.query}}!","type":"string"}]}"""),
                Message("m", """{"template":"你好，{{who}}","terminal":true}""")),
            E(Seq("b", "v"), Seq("v", "m")),
            Variables(("who", "string")));

        var result = await RunAsync(workflow);

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        Assert.Equal("你好，hi!", result.Canvas.FinalOutput?.Content);
        Assert.Equal("hi!", result.Canvas.GetVariable("who")?.ToString());
    }

    [Fact]
    public async Task 扇出扇入汇合应幂等且只执行一次()
    {
        var workflow = Build(
            N(Begin("b"), Message("split", """{"template":"s"}"""),
                Message("m1", """{"template":"左"}"""), Message("m2", """{"template":"右"}"""),
                Message("join", """{"template":"{{m1.content}}|{{m2.content}}","terminal":true}""")),
            E(Seq("b", "split"),
                FanOut("split", "m1"), FanOut("split", "m2"),
                FanIn("m1", "join", dataFrom: "m1"), FanIn("m2", "join")));

        var result = await RunAsync(workflow, concurrency: 2);

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        Assert.Equal(5, result.Canvas.UsedNodes);
        Assert.Equal("左|右", result.Canvas.FinalOutput?.Content);
        Assert.Single(result.Canvas.Outputs, static pair => pair.Key == "join");
    }

    [Fact]
    public async Task 工具失败_默认_failFast_应终止后继()
    {
        var ports = CreatePorts();
        ports.Tool.InvokeAsync(Arg.Any<AiToolInvokeRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("boom"));

        var workflow = Build(
            N(Begin("b"), Tool("t", """{"toolName":"risk"}"""), Message("m", """{"template":"x"}""")),
            E(Seq("b", "t"), Seq("t", "m")));

        var observer = Substitute.For<IAiRunObserver>();
        var result = await RunAsync(workflow, ports, observer);

        Assert.Equal(AiWorkflowRunStatuses.Failed, result.Status);
        Assert.Equal(AiOrchestrationRunCodes.NodeFailed, result.ErrorCode);
        Assert.False(result.Canvas.Outputs.ContainsKey("m"));
        observer.Received().NodeFailedAsync(Arg.Any<AiCompiledNode>(), AiOrchestrationRunCodes.NodeFailed,
            Arg.Any<string>(), true);
    }

    [Fact]
    public async Task 工具失败_声明_failFast_为假应跳过后继但不终止其他分支()
    {
        var ports = CreatePorts();
        ports.Tool.InvokeAsync(Arg.Any<AiToolInvokeRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("boom"));

        var workflow = Build(
            N(Begin("b"), Tool("t", """{"toolName":"risk","failFast":false}"""),
                Message("m", """{"template":"x"}""")),
            E(Seq("b", "t"), Seq("t", "m")));

        var observer = Substitute.For<IAiRunObserver>();
        var result = await RunAsync(workflow, ports, observer);

        Assert.Equal(AiWorkflowRunStatuses.Failed, result.Status);
        Assert.False(result.Canvas.Outputs.ContainsKey("m"));
        observer.Received().NodeFailedAsync(Arg.Any<AiCompiledNode>(), AiOrchestrationRunCodes.NodeFailed,
            Arg.Any<string>(), false);
    }

    [Fact]
    public async Task 模型预算越限应收敛为_NeedsAttention()
    {
        var ports = CreatePorts();
        ports.Model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeModelResult("partial", null, 10, 5, "model-a", null, BudgetExceeded: true));

        var workflow = Build(
            N(Begin("b"), Llm("l", """{"modelKey":"k","systemInstruction":"s"}"""),
                Message("m", """{"template":"{{l.content}}","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m")));

        var result = await RunAsync(workflow, ports);

        Assert.Equal(AiWorkflowRunStatuses.NeedsAttention, result.Status);
        Assert.Equal(AiChatErrorCodes.QuotaExceeded, result.ErrorCode);
        Assert.Contains(result.Canvas.FailedNodes, node => node.Code == AiChatErrorCodes.QuotaExceeded);
    }

    [Fact]
    public async Task 节点数预算越限应在预算边界收敛()
    {
        var workflow = Build(
            N(Begin("b"), Message("m", """{"template":"x"}""")),
            E(Seq("b", "m")));

        var result = await RunAsync(workflow, budgetNodes: 1);

        Assert.Equal(AiWorkflowRunStatuses.NeedsAttention, result.Status);
        Assert.Equal(AiOrchestrationRunCodes.MaxNodesExceeded, result.ErrorCode);
        Assert.Equal(1, result.Canvas.UsedNodes);
        Assert.False(result.Canvas.Outputs.ContainsKey("m"));
    }

    [Fact]
    public async Task 人工填表应挂起并携带表单快照()
    {
        var workflow = Build(
            N(Begin("b"), UserFillUp("f", """{"formTitle":"补充信息","requiredFields":["email"]}""")),
            E(Seq("b", "f")));

        var result = await RunAsync(workflow);

        Assert.Equal(AiWorkflowRunStatuses.WaitingForUser, result.Status);
        Assert.NotNull(result.Suspend);
        Assert.Equal(AiOrchestrationRunCodes.UserFillUpAction, result.Suspend!.ActionKind);
        Assert.Equal("f", result.Suspend.NodeId);
        Assert.Contains("email", result.Suspend.RequiredFields);
    }

    [Fact]
    public async Task 挂起时落库的检查点应携带待办明细()
    {
        var workflow = Build(
            N(Begin("b"), UserFillUp("f", """{"formTitle":"补充信息","requiredFields":["email"]}""")),
            E(Seq("b", "f")));

        var observer = Substitute.For<IAiRunObserver>();
        AiRunCheckpoint? written = null;
        observer.CheckpointWrittenAsync(Arg.Any<AiRunCheckpoint>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                written = call.Arg<AiRunCheckpoint>();
                return new ValueTask<long>(1);
            });

        var result = await RunAsync(workflow, observer: observer);

        Assert.Equal(AiWorkflowRunStatuses.WaitingForUser, result.Status);
        Assert.NotNull(written);
        var restored = AiCanvasState.Restore(written!.Canvas.ToJson());
        Assert.NotNull(restored.PendingSuspend);
        Assert.Equal("f", restored.PendingSuspend!.NodeId);
        Assert.Contains("email", restored.PendingSuspend.RequiredFields);
    }

    [Fact]
    public async Task 工具写提案应挂起等待人工确认()
    {
        var ports = CreatePorts();
        var action = new AiPendingAction(9, "确认扣款", "approval", "即将扣减 100 元",
            ActionKind: "approval", DetailsJson: "{\"amount\":100}", ToolKey: "billing");
        ports.Tool.InvokeAsync(Arg.Any<AiToolInvokeRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiToolInvokeResult("pending", action));

        var workflow = Build(
            N(Begin("b"), Tool("t", """{"toolName":"billing","argumentsTemplate":"{}"}""")),
            E(Seq("b", "t")));

        var result = await RunAsync(workflow, ports);

        Assert.Equal(AiWorkflowRunStatuses.WaitingForUser, result.Status);
        Assert.NotNull(result.Suspend);
        Assert.Equal("approval", result.Suspend!.ActionKind);
        Assert.Same(action, result.Suspend.PendingAction);
    }

    [Fact]
    public async Task 代码节点应经execute_code工具执行并回传输出()
    {
        var ports = CreatePorts();
        AiToolInvokeRequest? captured = null;
        ports.Tool.InvokeAsync(Arg.Any<AiToolInvokeRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                captured = call.Arg<AiToolInvokeRequest>();
                return new AiToolInvokeResult("""{"status":"ok","stdout":"42"}""");
            });

        var workflow = Build(
            N(Begin("b"), Code("c", """{"lang":"python","script":"print('hi')"}"""),
                Message("m", """{"template":"{{c.content}}","terminal":true}""")),
            E(Seq("b", "c"), Seq("c", "m")));

        var result = await RunAsync(workflow, ports);

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        Assert.NotNull(captured);
        Assert.Equal(AiSandboxToolNames.ExecuteCode, captured!.Name);
        using var arguments = JsonDocument.Parse(captured.ArgumentsJson);
        Assert.Equal("python", arguments.RootElement.GetProperty("language").GetString());
        Assert.Equal("print('hi')", arguments.RootElement.GetProperty("script").GetString());
        Assert.False(arguments.RootElement.TryGetProperty("timeoutSeconds", out _));
        Assert.Equal("""{"status":"ok","stdout":"42"}""", result.Canvas.Outputs["c"].Content);
    }

    [Fact]
    public async Task 代码节点显式覆盖超时且声明脱敏时应生效()
    {
        var ports = CreatePorts();
        AiToolInvokeRequest? captured = null;
        ports.Tool.InvokeAsync(Arg.Any<AiToolInvokeRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                captured = call.Arg<AiToolInvokeRequest>();
                return new AiToolInvokeResult("原始输出");
            });
        ports.Mask.MaskAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult("[M]" + call.Arg<string>()));

        var workflow = Build(
            N(Begin("b"), Code("c", """{"lang":"javascript","script":"console.log(1)","timeoutSeconds":7,"maskResult":true}"""),
                Message("m", """{"template":"{{c.content}}","terminal":true}""")),
            E(Seq("b", "c"), Seq("c", "m")));

        var result = await RunAsync(workflow, ports);

        Assert.True(result.Status == AiWorkflowRunStatuses.Succeeded,
            $"status={result.Status} code={result.ErrorCode} failed={string.Join(';', result.Canvas.FailedNodes.Select(static node => $"{node.NodeId}:{node.Code}:{node.Message}"))}");
        using var arguments = JsonDocument.Parse(captured!.ArgumentsJson);
        Assert.Equal(7, arguments.RootElement.GetProperty("timeoutSeconds").GetInt32());
        Assert.Equal("javascript", arguments.RootElement.GetProperty("language").GetString());
        Assert.StartsWith("[M]", result.Canvas.Outputs["c"].Content);
    }

    [Fact]
    public void 画布检查点序列化应可无损恢复()
    {
        var canvas = new AiCanvasState
        {
            RunId = 7,
            RunKey = "rk",
            Source = "chat",
            AgentId = 1,
            AgentVersionId = 2,
            SessionId = "s",
        };
        canvas.SetVariable("who", JsonElementParse("\"小明\""));
        canvas.SetOutput("m1", new AiNodeOutput("左", "model-a", 3, 4, Terminal: true));

        var restored = AiCanvasState.Restore(canvas.ToJson());

        Assert.Equal(canvas.RunId, restored.RunId);
        Assert.Equal(canvas.UsedNodes, restored.UsedNodes);
        Assert.Equal(canvas.InputTokens, restored.InputTokens);
        Assert.Equal(canvas.OutputTokens, restored.OutputTokens);
        Assert.Equal("小明", restored.GetVariable("who")?.ToString());
        Assert.Equal(canvas.Outputs["m1"].Content, restored.Outputs["m1"].Content);
        Assert.Equal("variables:who", restored.Variables.Keys.Single());
        Assert.Equal(canvas.FinalOutput, restored.FinalOutput);
    }

    [Fact]
    public async Task 顶层大模型直连终态消息且有观察者应启用延迟流式()
    {
        var ports = CreateStreamPorts(new AiNodeStreamFrame("回答"));
        var observer = Substitute.For<IAiRunObserver>();

        var workflow = Build(
            N(Begin("b"), Llm("l", """{"modelKey":"k","systemInstruction":"s"}"""),
                Message("m", """{"template":"{{l.content}}","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m")));

        var result = await RunAsync(workflow, ports, observer);

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        ports.Model.Received().OpenStreamAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>());
        observer.Received().NodeStreamingAsync(Arg.Is<AiCompiledNode>(node => node.NodeId == "l"),
            Arg.Is<AiNodeStreamFrame>(frame => frame.Delta == "回答"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 无观察者的运行不应启用延迟流式()
    {
        var ports = CreateStreamPorts(new AiNodeStreamFrame("回答"));

        var workflow = Build(
            N(Begin("b"), Llm("l", """{"modelKey":"k","systemInstruction":"s"}"""),
                Message("m", """{"template":"{{l.content}}","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m")));

        var result = await RunAsync(workflow, ports);

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        ports.Model.DidNotReceive().OpenStreamAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>());
        ports.Model.Received().InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 含写工具的智能体不应参与延迟流式()
    {
        var ports = CreateStreamPorts(new AiNodeStreamFrame("回答"));

        var workflow = Build(
            N(Begin("b"), Agent("a", """{"modelKey":"k","systemInstruction":"s","allowWriteTools":true}"""),
                Message("m", """{"template":"{{a.content}}","terminal":true}""")),
            E(Seq("b", "a"), Seq("a", "m")));

        var result = await RunAsync(workflow, ports, Substitute.For<IAiRunObserver>());

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        ports.Agent.DidNotReceive().RunStreamAsync(Arg.Any<AiNodeAgentRequest>(), Arg.Any<CancellationToken>());
        ports.Agent.Received().RunAsync(Arg.Any<AiNodeAgentRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 结构化输出大模型不应参与延迟流式()
    {
        var ports = CreateStreamPorts(new AiNodeStreamFrame("回答"));

        var workflow = Build(
            N(Begin("b"), Llm("l", """{"modelKey":"k","systemInstruction":"s","structuredOutput":{"type":"json"}}"""),
                Message("m", """{"template":"{{l.content}}","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m")));

        var result = await RunAsync(workflow, ports, Substitute.For<IAiRunObserver>());

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        ports.Model.DidNotReceive().OpenStreamAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>());
        ports.Model.Received().InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 下游非终态消息不应启用延迟流式()
    {
        var ports = CreateStreamPorts(new AiNodeStreamFrame("回答"));

        var workflow = Build(
            N(Begin("b"), Llm("l", """{"modelKey":"k","systemInstruction":"s"}"""),
                Message("mid", """{"template":"{{l.content}}"}"""),
                Message("m", """{"template":"{{mid.content}}","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "mid"), Seq("mid", "m")));

        var result = await RunAsync(workflow, ports, Substitute.For<IAiRunObserver>());

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        ports.Model.DidNotReceive().OpenStreamAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 流式思考增量应以_reasoning_相位转发()
    {
        var ports = CreateStreamPorts(new AiNodeStreamFrame(string.Empty, ReasoningDelta: "推理"));
        var observer = Substitute.For<IAiRunObserver>();

        var workflow = Build(
            N(Begin("b"), Llm("l", """{"modelKey":"k","systemInstruction":"s"}"""),
                Message("m", """{"template":"{{l.content}}","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m")));

        var result = await RunAsync(workflow, ports, observer);

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        observer.Received().NodeStreamingAsync(Arg.Is<AiCompiledNode>(node => node.NodeId == "l"),
            Arg.Is<AiNodeStreamFrame>(frame => frame.ReasoningDelta == "推理"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task grounding_应把_ID_n_重写为正式脚标并与_citations_对齐()
    {
        var citation1 = Citation(1001);
        var citation2 = Citation(1002);
        var retrieval = Substitute.For<IKnowledgeRetriever>();
        retrieval.RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new AiKnowledgeRetrievalResult(
                [new AiChatHistoryMessage("system", "参见[ID:1]与[ID:2]")], [citation1, citation2])));

        var binder = Substitute.For<IAiCitationBinder>();
        binder.BindAsync(Arg.Any<AiCitationBindRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var request = call.Arg<AiCitationBindRequest>();
                return Task.FromResult(new AiCitationBindResult(
                    request.Answer.Replace("[ID:1]", "[1]").Replace("[ID:2]", "[2]"),
                    request.Injected));
            });

        var workflow = Build(
            N(Begin("b"), Retrieval("r", """{"knowledgeIds":[101]}"""),
                Message("m", """{"template":"{{r.content}}","grounding":true,"terminal":true}""")),
            E(Seq("b", "r"), Seq("r", "m")));

        var result = await RunAsync(workflow, CreatePorts(retrieval, binder));

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        Assert.Equal("参见[1]与[2]", result.Canvas.FinalOutput?.Content);
        Assert.Equal([1001L, 1002L], result.Canvas.FinalOutput?.Citations?.Select(static item => item.ChunkId));
    }

    [Fact]
    public async Task grounding_未装配引用绑定端口应保持原文且不泄露内部标记()
    {
        var retrieval = Substitute.For<IKnowledgeRetriever>();
        retrieval.RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new AiKnowledgeRetrievalResult(
                [new AiChatHistoryMessage("system", "参见[ID:1]")], [Citation(1001)])));

        var workflow = Build(
            N(Begin("b"), Retrieval("r", """{"knowledgeIds":[101]}"""),
                Message("m", """{"template":"{{r.content}}","grounding":true,"terminal":true}""")),
            E(Seq("b", "r"), Seq("r", "m")));

        var result = await RunAsync(workflow, CreatePorts(retrieval, null));

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        Assert.Equal("参见[ID:1]", result.Canvas.FinalOutput?.Content);
        Assert.NotNull(result.Canvas.FinalOutput?.Citations);
        Assert.Equal([1001L], result.Canvas.FinalOutput!.Citations!.Select(static item => item.ChunkId));
    }

    [Fact]
    public async Task 检索节点应按默认预算放大字符上限并透传_token_预算()
    {
        AiKnowledgeRetrievalRequest? seen = null;
        var retrieval = Substitute.For<IKnowledgeRetriever>();
        retrieval.RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                seen = call.Arg<AiKnowledgeRetrievalRequest>();
                return Task.FromResult(new AiKnowledgeRetrievalResult([], []));
            });

        var workflow = Build(
            N(Begin("b"), Retrieval("r", """{"knowledgeIds":[101]}"""),
                Message("m", """{"template":"{{r.content}}","terminal":true}""")),
            E(Seq("b", "r"), Seq("r", "m")));

        var result = await RunAsync(workflow, CreatePorts(retrieval));

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        retrieval.Received(1).RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>());
        Assert.NotNull(seen);
        Assert.Equal(120_000, seen!.MaxContextChars);
        Assert.Equal(30_000, seen.CitationTokenBudget);
    }

    [Theory]
    [InlineData(5_000, 20_000)]
    [InlineData(60_000, 200_000)]
    [InlineData(0, 200_000)]
    public async Task 检索节点预算参数应决定字符上限(int budget, int expectedChars)
    {
        AiKnowledgeRetrievalRequest? seen = null;
        var retrieval = Substitute.For<IKnowledgeRetriever>();
        retrieval.RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                seen = call.Arg<AiKnowledgeRetrievalRequest>();
                return Task.FromResult(new AiKnowledgeRetrievalResult([], []));
            });

        var workflow = Build(
            N(Begin("b"), Retrieval("r", $$"""{"knowledgeIds":[101],"citationTokenBudget":{{budget}}}"""),
                Message("m", """{"template":"{{r.content}}","terminal":true}""")),
            E(Seq("b", "r"), Seq("r", "m")));

        var result = await RunAsync(workflow, CreatePorts(retrieval));

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        Assert.NotNull(seen);
        Assert.Equal(expectedChars, seen!.MaxContextChars);
        Assert.Equal(budget, seen.CitationTokenBudget);
    }

    private static AiNodePorts CreateStreamPorts(params AiNodeStreamFrame[] frames)
    {
        var ports = CreatePorts();
        ports.Model.OpenStreamAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => ToStreamAsync(frames, call.Arg<CancellationToken>()));
        return ports;
    }

    private static async IAsyncEnumerable<AiNodeStreamFrame> ToStreamAsync(
        AiNodeStreamFrame[] frames,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        foreach (var frame in frames)
        {
            yield return frame;
        }

        await Task.CompletedTask;
    }

    private static AiChatCitation Citation(long chunkId) => new(1, "库", 2, "文件.pdf", chunkId, 1, "片段", 0.9);

    private static async Task<AiWorkflowRunResult> RunConditionAsync(int score)
    {
        var workflow = Build(
            N(Begin("b"), Condition("c"),
                Message("d1", """{"template":"高分","terminal":true}"""),
                Message("d2", """{"template":"兜底","terminal":true}""")),
            E(Seq("b", "c"), Branch("c", "d1", "score >= 90"), Branch("c", "d2", null)),
            Variables(("score", "number", score)));
        return await RunAsync(workflow);
    }

    private static async Task<AiWorkflowRunResult> RunAsync(
        AiCompiledWorkflow workflow,
        AiNodePorts? ports = null,
        IAiRunObserver? observer = null,
        int budgetNodes = 100,
        int concurrency = 1)
    {
        var runner = new AiWorkflowRunner(
            Options.Create(new AiOrchestrationOptions { MaxConcurrentNodes = concurrency }),
            AiNodeHandlerSet.CreateDefault(),
            TimeProvider.System);

        var request = new AiWorkflowRunRequest(7, "run-key", "chat", 1, 2, "session-1", 42, "tester",
            "hi", null, [], new AiAgentKnowledgeConfig(), budgetNodes, BudgetTokens: 0);

        return await runner.ExecuteAsync(workflow, request, ports ?? CreatePorts(), observer: observer);
    }

    private static AiCompiledWorkflow Build(
        AiWorkflowNode[] nodes,
        AiWorkflowEdge[] edges,
        IReadOnlyDictionary<string, AiWorkflowVariable>? variables = null)
        => _compiler.BuildExecutable(
            new AiWorkflowDsl(AiWorkflowDsl.SupportedSchemaVersion, nodes, edges, variables));

    private static AiNodePorts CreatePorts(
        IKnowledgeRetriever? retrieval = null, IAiCitationBinder? citationBinder = null)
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

        var retriever = retrieval ?? Substitute.For<IKnowledgeRetriever>();
        if (retrieval is null)
        {
            retriever.RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new AiKnowledgeRetrievalResult([], [])));
        }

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

        return new AiNodePorts(model, agent, tool, retriever, quota, mask, citationBinder);
    }

    private static JsonElement JsonElementParse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static AiWorkflowNode[] N(params AiWorkflowNode[] nodes) => nodes;

    private static AiWorkflowEdge[] E(params AiWorkflowEdge[] edges) => edges;

    private static AiWorkflowNode Begin(string id) => new(id, AiNodeTypes.Begin, $"{id}-开始");

    private static AiWorkflowNode Condition(string id) => new(id, AiNodeTypes.Condition, $"{id}-条件");

    private static AiWorkflowNode Message(string id, string parameters) =>
        new(id, AiNodeTypes.Message, $"{id}-消息", Params(parameters));

    private static AiWorkflowNode Llm(string id, string parameters) =>
        new(id, AiNodeTypes.Llm, $"{id}-大模型", Params(parameters));

    private static AiWorkflowNode Agent(string id, string parameters) =>
        new(id, AiNodeTypes.Agent, $"{id}-智能体", Params(parameters));

    private static AiWorkflowNode Retrieval(string id, string parameters) =>
        new(id, AiNodeTypes.Retrieval, $"{id}-检索", Params(parameters));

    private static AiWorkflowNode Tool(string id, string parameters) =>
        new(id, AiNodeTypes.Tool, $"{id}-工具", Params(parameters));

    private static AiWorkflowNode Variable(string id, string parameters) =>
        new(id, AiNodeTypes.Variable, $"{id}-变量", Params(parameters));

    private static AiWorkflowNode Code(string id, string parameters) =>
        new(id, AiNodeTypes.Code, $"{id}-代码", Params(parameters));

    private static AiWorkflowNode UserFillUp(string id, string parameters) =>
        new(id, AiNodeTypes.UserFillUp, $"{id}-填表", Params(parameters));

    private static AiWorkflowEdge Seq(string from, string to) => new(from, to, AiEdgeKinds.Sequential);

    private static AiWorkflowEdge Branch(string from, string to, string? condition) =>
        new(from, to, AiEdgeKinds.Branch, condition);

    private static AiWorkflowEdge FanOut(string from, string to) => new(from, to, AiEdgeKinds.FanOut);

    private static AiWorkflowEdge FanIn(string from, string to, string? dataFrom = null) =>
        new(from, to, AiEdgeKinds.FanIn, null, dataFrom);

    private static Dictionary<string, AiWorkflowVariable> Variables(params (string Name, string Type)[] items)
        => items.ToDictionary(item => item.Name, item => new AiWorkflowVariable(item.Type));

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
