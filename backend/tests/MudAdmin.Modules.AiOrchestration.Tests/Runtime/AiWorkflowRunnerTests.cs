using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components;
using MudAdmin.Modules.AiOrchestration.Components.Nodes;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.Modules.AiOrchestration.Tests;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MudAdmin.Modules.AiOrchestration.Tests.Runtime;

/// <summary>
/// DAG 执行器行为测试：线性推进、条件互斥路由、变量/模板渲染、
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
        Assert.True(HasNodeFailed(observer, AiOrchestrationRunCodes.NodeFailed, true));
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
        Assert.True(HasNodeFailed(observer, AiOrchestrationRunCodes.NodeFailed, false));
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
            .Returns(1L)
            .AndDoes(call => written = call.Arg<AiRunCheckpoint>());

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
        observer.AcceptsStreaming.Returns(true);

        var workflow = Build(
            N(Begin("b"), Llm("l", """{"modelKey":"k","systemInstruction":"s"}"""),
                Message("m", """{"template":"{{l.content}}","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m")));

        var result = await RunAsync(workflow, ports, observer);

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        ports.Model.Received(1).OpenStreamAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>());
        await observer.Received(1).NodeStreamingAsync(Arg.Is<AiCompiledNode>(node => node.NodeId == "l"),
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
        await ports.Model.Received(1).InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>());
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
        await ports.Agent.Received(1).RunAsync(Arg.Any<AiNodeAgentRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 结构化输出大模型不应参与延迟流式()
    {
        var ports = CreateStreamPorts(new AiNodeStreamFrame("回答"));
        ports.Model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeModelResult("""{"answer":"ok"}""", null, 10, 5, "model-a", null, BudgetExceeded: false));

        var workflow = Build(
            N(Begin("b"), Llm("l", """{"modelKey":"k","systemInstruction":"s","structuredOutput":{"type":"object","additionalProperties":false,"required":["answer"],"properties":{"answer":{"type":"string"}}}}"""),
                Message("m", """{"template":"{{l.content}}","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m")));

        var result = await RunAsync(workflow, ports, Substitute.For<IAiRunObserver>());

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        ports.Model.DidNotReceive().OpenStreamAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>());
        await ports.Model.Received(1).InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>());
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
        observer.AcceptsStreaming.Returns(true);

        var workflow = Build(
            N(Begin("b"), Llm("l", """{"modelKey":"k","systemInstruction":"s"}"""),
                Message("m", """{"template":"{{l.content}}","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m")));

        var result = await RunAsync(workflow, ports, observer);

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        await observer.Received(1).NodeStreamingAsync(Arg.Is<AiCompiledNode>(node => node.NodeId == "l"),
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
            N(Begin("b"), Retrieval("r", """{"knowledgeIds":["101"]}"""),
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
            N(Begin("b"), Retrieval("r", """{"knowledgeIds":["101"]}"""),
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
            N(Begin("b"), Retrieval("r", """{"knowledgeIds":["101"]}"""),
                Message("m", """{"template":"{{r.content}}","terminal":true}""")),
            E(Seq("b", "r"), Seq("r", "m")));

        var result = await RunAsync(workflow, CreatePorts(retrieval));

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        await retrieval.Received(1).RetrieveAsync(Arg.Any<AiKnowledgeRetrievalRequest>(), Arg.Any<CancellationToken>());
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
            N(Begin("b"), Retrieval("r", $$"""{"knowledgeIds":["101"],"citationTokenBudget":{{budget}}}"""),
                Message("m", """{"template":"{{r.content}}","terminal":true}""")),
            E(Seq("b", "r"), Seq("r", "m")));

        var result = await RunAsync(workflow, CreatePorts(retrieval));

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        Assert.NotNull(seen);
        Assert.Equal(expectedChars, seen!.MaxContextChars);
        Assert.Equal(budget, seen.CitationTokenBudget);
    }

    [Fact]
    public async Task 墙钟预算越限应收敛为_WALL_CLOCK_EXCEEDED()
    {
        var workflow = Build(
            N(Begin("b"), Message("m", """{"template":"x","terminal":true}""")),
            E(Seq("b", "m")));

        var clock = new SteppingTimeProvider(new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero),
            TimeSpan.FromHours(1));
        var result = await RunAsync(workflow, budgetWallClockSeconds: 300, clock: clock);

        // 墙钟只在批次收敛后判定：第一个批次开始前即越限，整场不执行任何节点
        Assert.Equal(AiWorkflowRunStatuses.NeedsAttention, result.Status);
        Assert.Equal(AiOrchestrationRunCodes.WallClockExceeded, result.ErrorCode);
        Assert.Equal(0, result.Canvas.UsedNodes);
    }

    [Fact]
    public async Task 流式端口未上报用量时应按估算回退而不是记零()
    {
        var ports = CreateStreamPorts(new AiNodeStreamFrame("回答"));
        var observer = Substitute.For<IAiRunObserver>();
        observer.AcceptsStreaming.Returns(true);

        var workflow = Build(
            N(Begin("b"), Llm("l", """{"modelKey":"k","systemInstruction":"s"}"""),
                Message("m", """{"template":"{{l.content}}","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m")));

        var result = await RunAsync(workflow, ports, observer);

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        Assert.True(result.Canvas.InputTokens > 0, "缺少用量时输入 token 应按估算回退");
        Assert.True(result.Canvas.OutputTokens > 0, "缺少用量时输出 token 应按估算回退");
    }

    [Fact]
    public async Task 流式完成帧上报的累计用量应原样入账()
    {
        var ports = CreateStreamPorts(
            new AiNodeStreamFrame("回"),
            new AiNodeStreamFrame(string.Empty, Done: true, Usage: new AiNodeUsage(11, 7)));
        var observer = Substitute.For<IAiRunObserver>();
        observer.AcceptsStreaming.Returns(true);

        var workflow = Build(
            N(Begin("b"), Llm("l", """{"modelKey":"k","systemInstruction":"s"}"""),
                Message("m", """{"template":"{{l.content}}","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m")));

        var result = await RunAsync(workflow, ports, observer);

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        Assert.Equal(11, result.Canvas.InputTokens);
        Assert.Equal(7, result.Canvas.OutputTokens);
    }

    [Fact]
    public async Task 结构化输出应容忍代码围栏并在修复重试内成功()
    {
        var ports = CreatePorts();
        var calls = 0;
        ports.Model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                calls++;
                return calls == 1
                    ? new AiNodeModelResult("这不是 JSON", null, 10, 5, "model-a", null, BudgetExceeded: false)
                    : new AiNodeModelResult("""
                        ```json
                        {"answer":"ok"}
                        ```
                        """, null, 10, 5, "model-a", null, BudgetExceeded: false);
            });

        var workflow = Build(
            N(Begin("b"), Llm("l",
                    """{"modelKey":"k","systemInstruction":"s","structuredOutput":{"type":"object","additionalProperties":false,"required":["answer"],"properties":{"answer":{"type":"string"}}}}"""),
                Message("m", """{"template":"{{l.content}}","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m")));

        var result = await RunAsync(workflow, ports);

        Assert.True(result.Status == AiWorkflowRunStatuses.Succeeded,
            $"status={result.Status} code={result.ErrorCode} failed={string.Join(';', result.Canvas.FailedNodes.Select(static node => $"{node.NodeId}:{node.Code}:{node.Message}"))}");
        Assert.Equal(2, calls);
        Assert.Equal("""{"answer":"ok"}""", result.Canvas.Outputs["l"].Content);
    }

    [Fact]
    public async Task 结构化输出非对象_schema_应解包单属性包装()
    {
        var ports = CreatePorts();
        ports.Model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeModelResult("""{"value":"hello"}""", null, 10, 5, "model-a", null,
                BudgetExceeded: false));

        var workflow = Build(
            N(Begin("b"), Llm("l",
                    """{"modelKey":"k","systemInstruction":"s","structuredOutput":{"type":"string"}}"""),
                Message("m", """{"template":"{{l.content}}","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m")));

        var result = await RunAsync(workflow, ports);

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        Assert.Equal("\"hello\"", result.Canvas.Outputs["l"].Content);
    }

    [Fact]
    public async Task 结构化输出始终非法应有界重试并收敛_STRUCTURED_OUTPUT_INVALID()
    {
        var ports = CreatePorts();
        ports.Model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeModelResult("bad", null, 10, 5, "model-a", null, BudgetExceeded: false));

        var workflow = Build(
            N(Begin("b"), Llm("l",
                    """{"modelKey":"k","systemInstruction":"s","structuredOutput":{"type":"object","additionalProperties":false,"required":["answer"],"properties":{"answer":{"type":"string"}}}}"""),
                Message("m", """{"template":"{{l.content}}","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m")));

        var result = await RunAsync(workflow, ports);

        Assert.Equal(AiWorkflowRunStatuses.Failed, result.Status);
        Assert.Equal(AiOrchestrationRunCodes.StructuredOutputInvalid, result.ErrorCode);
        Assert.Contains(result.Canvas.FailedNodes,
            node => node.NodeId == "l" && node.Code == AiOrchestrationRunCodes.StructuredOutputInvalid);
        await ports.Model.Received(3).InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task inputMap_别名应在节点模板中解析到指定上游输出()
    {
        AiNodeModelRequest? seen = null;
        var ports = CreatePorts();
        ports.Model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                seen = call.Arg<AiNodeModelRequest>();
                return new AiNodeModelResult("模型回答", null, 10, 5, "model-a", null, BudgetExceeded: false);
            });

        var workflow = Build(
            N(Begin("b"),
                Message("a", """{"template":"左"}"""),
                Message("c", """{"template":"右"}"""),
                Llm("l",
                    """{"modelKey":"k","systemInstruction":"s","userTemplate":"{{left.content}}|{{right.content}}","inputMap":{"left":"a","right":"c"}}"""),
                Message("m", """{"template":"{{l.content}}","terminal":true}""")),
            E(Seq("b", "a"), Seq("b", "c"), Seq("a", "l"), Seq("c", "l"), Seq("l", "m")));

        var result = await RunAsync(workflow, ports);

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        Assert.NotNull(seen);
        Assert.Equal("左|右", Assert.Single(seen!.Messages).Content);
    }

    [Fact]
    public async Task 外部叫停后节点边界应停推进并写一次_run_cancelled()
    {
        var runs = Substitute.For<IAiWorkflowRunStore>();
        runs.GetAsync(7, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SysAiWorkflowRun?>(new SysAiWorkflowRun
            {
                Id = 7,
                RunKey = "run-key",
                Status = AiWorkflowRunStatuses.Cancelled
            }));
        var observer = Substitute.For<IAiRunObserver>();

        var workflow = Build(
            N(Begin("b"), Message("m", """{"template":"x","terminal":true}""")),
            E(Seq("b", "m")));

        var result = await RunAsync(workflow, observer: observer, runs: runs);

        Assert.Equal(AiWorkflowRunStatuses.Cancelled, result.Status);
        Assert.Equal(AiOrchestrationRunCodes.ExecutionCancelled, result.ErrorCode);
        Assert.Equal(0, result.Canvas.UsedNodes);
        await observer.Received(1).RunCancelledAsync(AiOrchestrationRunCodes.ExecutionCancelled,
            Arg.Any<CancellationToken>());
        await observer.DidNotReceiveWithAnyArgs().NodeStartedAsync(default!, default);
    }

    [Fact]
    public async Task 客户端断连不应写_run_cancelled_事件()
    {
        var observer = Substitute.For<IAiRunObserver>();
        var ports = CreatePorts();
        var cts = new CancellationTokenSource();
        cts.Cancel();
        // 模型调用在取消令牌已置位时抛出 OperationCanceledException，模拟消费端断连。
        ports.Model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new OperationCanceledException(cts.Token));

        var workflow = Build(
            N(Begin("b"), Llm("l", """{"modelKey":"k","systemInstruction":"s"}"""),
                Message("m", """{"template":"{{l.content}}","terminal":true}""")),
            E(Seq("b", "l"), Seq("l", "m")));

        var result = await RunAsync(workflow, ports, observer, ct: cts.Token);

        Assert.Equal(AiWorkflowRunStatuses.Cancelled, result.Status);
        Assert.Equal(AiOrchestrationRunCodes.ExecutionCancelled, result.ErrorCode);
        await observer.DidNotReceiveWithAnyArgs().RunCancelledAsync(default!, default);
    }

    [Fact]
    public async Task 工具写提案确认后应按提案主键幂等执行且不重复发起调用()
    {
        var action = new AiPendingAction(9, "确认扣款", "approval", "即将扣减 100 元",
            ActionKind: "approval", DetailsJson: "{\"amount\":100}", ToolKey: "billing");
        var ports = CreatePorts();
        ports.Tool.InvokeAsync(Arg.Any<AiToolInvokeRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiToolInvokeResult("pending", action));

        var workflow = Build(
            N(Begin("b"), Tool("t", """{"toolName":"billing","argumentsTemplate":"{}"}"""),
                Message("m", """{"template":"{{t.content}}","terminal":true}""")),
            E(Seq("b", "t"), Seq("t", "m")));

        var first = await RunAsync(workflow, ports);
        Assert.Equal(AiWorkflowRunStatuses.WaitingForUser, first.Status);
        Assert.Equal(9, first.Suspend!.PendingAction!.Id);

        var resumePorts = CreatePorts();
        resumePorts.Tool.ConfirmAsync(9, Arg.Any<AiNodeCallContext>(), Arg.Any<CancellationToken>())
            .Returns(new AiToolInvokeResult("已扣款"));
        var restored = AiCanvasState.Restore(first.Canvas.ToJson());
        var resume = new AiWorkflowRunResume("t", JsonElementParse("""{"confirmed":true}"""), restored);
        var second = await CreateRunner(concurrency: 1).ExecuteAsync(workflow, CreateRequest(), resumePorts, resume);

        Assert.True(second.Status == AiWorkflowRunStatuses.Succeeded,
            $"status={second.Status} code={second.ErrorCode}");
        Assert.Equal("已扣款", second.Canvas.FinalOutput?.Content);
        await resumePorts.Tool.Received(1).ConfirmAsync(9, Arg.Any<AiNodeCallContext>(), Arg.Any<CancellationToken>());
        await resumePorts.Tool.DidNotReceive().InvokeAsync(Arg.Any<AiToolInvokeRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 工具写提案驳回后应跳过执行且不调用确认()
    {
        var action = new AiPendingAction(9, "确认扣款", "approval", "即将扣减 100 元",
            ActionKind: "approval", DetailsJson: "{\"amount\":100}", ToolKey: "billing");
        var ports = CreatePorts();
        ports.Tool.InvokeAsync(Arg.Any<AiToolInvokeRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiToolInvokeResult("pending", action));

        var workflow = Build(
            N(Begin("b"), Tool("t", """{"toolName":"billing","argumentsTemplate":"{}"}"""),
                Message("m", """{"template":"{{t.content}}","terminal":true}""")),
            E(Seq("b", "t"), Seq("t", "m")));

        var first = await RunAsync(workflow, ports);

        var resumePorts = CreatePorts();
        var restored = AiCanvasState.Restore(first.Canvas.ToJson());
        var resume = new AiWorkflowRunResume("t", JsonElementParse("""{"confirmed":false}"""), restored);
        var second = await CreateRunner(concurrency: 1).ExecuteAsync(workflow, CreateRequest(), resumePorts, resume);

        Assert.True(second.Status == AiWorkflowRunStatuses.Succeeded,
            $"status={second.Status} code={second.ErrorCode}");
        Assert.Contains("驳回", second.Canvas.FinalOutput?.Content);
        await resumePorts.Tool.DidNotReceive().ConfirmAsync(Arg.Any<long>(), Arg.Any<AiNodeCallContext>(),
            Arg.Any<CancellationToken>());
        await resumePorts.Tool.DidNotReceive().InvokeAsync(Arg.Any<AiToolInvokeRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 智能体写提案确认后应只确认提案而不重放多轮运行()
    {
        var action = new AiPendingAction(12, "确认发布", "approval", "即将发布内容",
            ActionKind: "approval", DetailsJson: null, ToolKey: "cms");
        var ports = CreatePorts();
        ports.Agent.RunAsync(Arg.Any<AiNodeAgentRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeAgentResult("pending", null, 10, 5, 1, "model-a", null, action, false));

        var workflow = Build(
            N(Begin("b"),
                Agent("a", """{"modelKey":"k","systemInstruction":"s","allowWriteTools":true}"""),
                Message("m", """{"template":"{{a.content}}","terminal":true}""")),
            E(Seq("b", "a"), Seq("a", "m")));

        var first = await RunAsync(workflow, ports);
        Assert.Equal(AiWorkflowRunStatuses.WaitingForUser, first.Status);
        Assert.Equal(12, first.Suspend!.PendingAction!.Id);

        var resumePorts = CreatePorts();
        resumePorts.Tool.ConfirmAsync(12, Arg.Any<AiNodeCallContext>(), Arg.Any<CancellationToken>())
            .Returns(new AiToolInvokeResult("已发布"));
        var restored = AiCanvasState.Restore(first.Canvas.ToJson());
        var resume = new AiWorkflowRunResume("a", JsonElementParse("""{"confirmed":true}"""), restored);
        var second = await CreateRunner(concurrency: 1).ExecuteAsync(workflow, CreateRequest(), resumePorts, resume);

        Assert.True(second.Status == AiWorkflowRunStatuses.Succeeded,
            $"status={second.Status} code={second.ErrorCode}");
        Assert.Equal("已发布", second.Canvas.FinalOutput?.Content);
        await resumePorts.Tool.Received(1).ConfirmAsync(12, Arg.Any<AiNodeCallContext>(), Arg.Any<CancellationToken>());
        await resumePorts.Agent.DidNotReceive().RunAsync(Arg.Any<AiNodeAgentRequest>(), Arg.Any<CancellationToken>());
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
        int concurrency = 1,
        int budgetWallClockSeconds = 0,
        TimeProvider? clock = null,
        IAiWorkflowRunStore? runs = null,
        CancellationToken ct = default)
    {
        var runner = CreateRunner(concurrency, clock, runs);

        var request = new AiWorkflowRunRequest(7, "run-key", "chat", 1, 2, "session-1", 42, "tester",
            "hi", null, [], new AiAgentKnowledgeConfig(), budgetNodes, BudgetTokens: 0,
            budgetWallClockSeconds);

        return await runner.ExecuteAsync(workflow, request, ports ?? CreatePorts(), observer: observer, ct: ct);
    }

    /// <summary>
    /// 节点失败回调会由节点执行层与运行汇总层各上报一次，这里只断言目标 code 与 failFast 至少出现一次。
    /// </summary>
    private static bool HasNodeFailed(IAiRunObserver observer, string code, bool failFast)
        => observer.ReceivedCalls()
            .Where(static call => call.GetMethodInfo().Name == nameof(IAiRunObserver.NodeFailedAsync))
            .Select(static call => call.GetArguments())
            .Any(args => args.Length > 3
                && (string?)args[1] == code
                && args[3] is bool actual && actual == failFast);

    private static AiWorkflowRunner CreateRunner(int concurrency, TimeProvider? clock = null,
        IAiWorkflowRunStore? runs = null)
        => new(
            Options.Create(new AiOrchestrationOptions { MaxConcurrentNodes = concurrency }),
            AiNodeHandlerSet.CreateDefault(),
            clock ?? TimeProvider.System, NullLogger<AiNodeExecutionContext>.Instance,
            runs ?? Substitute.For<IAiWorkflowRunStore>());

    private static AiWorkflowRunRequest CreateRequest(int budgetNodes = 100)
        => new(7, "run-key", "chat", 1, 2, "session-1", 42, "tester",
            "hi", null, [], new AiAgentKnowledgeConfig(), budgetNodes, BudgetTokens: 0);

    /// <summary>每次读取前进一个步长的确定性时钟，用于墙钟预算越限用例。</summary>
    private sealed class SteppingTimeProvider(DateTimeOffset start, TimeSpan step) : TimeProvider
    {
        private int _calls;

        public override DateTimeOffset GetUtcNow()
            => start + step * ++_calls;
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
