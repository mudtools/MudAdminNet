using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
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
using NSubstitute.ExceptionExtensions;

namespace MudAdmin.Modules.AiOrchestration.Tests.Runtime;

/// <summary>事件 replay 脱敏/截断载荷、流式累积收录与录制回放确定性执行用例。</summary>
public class AiReplayPayloadAndRecordedTests
{
    private static readonly AiWorkflowCompiler _compiler = AiWorkflowCompilerForTest.Create();

    [Fact]
    public async Task 模型replay载荷应写入脱敏正文完整摘要与独立调用序号且不泄露原文()
    {
        var store = new ListEventStore();
        var recorder = CreateRecorder(store);
        var model = Substitute.For<IAiNodeModelInvoker>();
        model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeModelResult("电话13800001111", null, 4, 3, "model-a", null, false));
        var mask = Substitute.For<IAiNodeContentMaskPort>();
        mask.MaskAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<string>().Replace("13800001111", "[手机号]", StringComparison.Ordinal)));
        var ports = AiEventRecordingPorts.Wrap(CreateBasePorts(model, null, mask), recorder);
        var request = ModelRequest("m");

        await ports.Model.InvokeAsync(request);
        await ports.Model.InvokeAsync(request);

        var modelWrites = store.Writes.Where(static w => w.EventType == AiExecutionEventTypes.ModelCall).ToList();
        Assert.Equal(2, modelWrites.Count);
        using var first = JsonDocument.Parse(modelWrites[0].PayloadJson);
        var replay = first.RootElement.GetProperty("replay");
        Assert.Equal(0, replay.GetProperty("callIndex").GetInt32());
        Assert.Equal("model", replay.GetProperty("source").GetString());
        Assert.Equal("电话[手机号]", replay.GetProperty("responseContent").GetString());
        Assert.Equal(Sha256Hex("电话[手机号]"), replay.GetProperty("responseDigest").GetString());
        Assert.Equal(64, replay.GetProperty("requestDigest").GetString()!.Length);
        Assert.False(replay.GetProperty("truncated").GetBoolean());
        using var second = JsonDocument.Parse(modelWrites[1].PayloadJson);
        Assert.Equal(1, second.RootElement.GetProperty("replay").GetProperty("callIndex").GetInt32());
        Assert.DoesNotContain("13800001111", modelWrites[0].PayloadJson, StringComparison.Ordinal);
        await mask.Received(2).MaskAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 超长中文应按UTF8字节边界截断而摘要仍按完整脱敏文本计算()
    {
        var store = new ListEventStore();
        var recorder = CreateRecorder(store);
        var model = Substitute.For<IAiNodeModelInvoker>();
        model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeModelResult("中文测试abc", null, 1, 1, "model-a", null, false));
        var mask = PassThroughMask();
        var ports = AiEventRecordingPorts.Wrap(CreateBasePorts(model, null, mask), recorder, payloadMaxBytes: 7);

        await ports.Model.InvokeAsync(ModelRequest("m"));

        using var payload = JsonDocument.Parse(store.Writes.Single(w => w.EventType == AiExecutionEventTypes.ModelCall).PayloadJson);
        var replay = payload.RootElement.GetProperty("replay");
        Assert.Equal("中文", replay.GetProperty("responseContent").GetString());
        Assert.True(replay.GetProperty("truncated").GetBoolean());
        Assert.Equal(Sha256Hex("中文测试abc"), replay.GetProperty("responseDigest").GetString());
    }

    [Fact]
    public async Task 流式模型调用应原样转发帧并只在收束后写一条replay模型事件()
    {
        var store = new ListEventStore();
        var recorder = CreateRecorder(store);
        var model = Substitute.For<IAiNodeModelInvoker>();
        model.OpenStreamAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(Frames());
        var ports = AiEventRecordingPorts.Wrap(CreateBasePorts(model, null, PassThroughMask()), recorder);
        var deltas = new List<string>();

        await foreach (var frame in ports.Model.OpenStreamAsync(ModelRequest("m")))
        {
            deltas.Add(frame.Delta);
        }

        Assert.Equal(["你", "好", "呀"], deltas);
        using var payload = JsonDocument.Parse(store.Writes.Single(w => w.EventType == AiExecutionEventTypes.ModelCall).PayloadJson);
        Assert.Equal("你好呀", payload.RootElement.GetProperty("replay").GetProperty("responseContent").GetString());
        Assert.Equal(4, payload.RootElement.GetProperty("inputTokens").GetInt32());

        static async IAsyncEnumerable<AiNodeStreamFrame> Frames([EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            yield return new AiNodeStreamFrame("你");
            yield return new AiNodeStreamFrame("好");
            yield return new AiNodeStreamFrame("呀", Done: true, Usage: new AiNodeUsage(4, 3));
        }
    }

    [Fact]
    public async Task 智能体调用应标记source为agent且与模型分开计数()
    {
        var store = new ListEventStore();
        var recorder = CreateRecorder(store);
        var model = Substitute.For<IAiNodeModelInvoker>();
        model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeModelResult("模型结果", null, 1, 1, "model-a", null, false));
        var agent = Substitute.For<IAiNodeAgentRunner>();
        agent.RunAsync(Arg.Any<AiNodeAgentRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeAgentResult("智能体结果", null, 1, 1, 0, "model-a", null, null, false));
        var ports = AiEventRecordingPorts.Wrap(CreateBasePorts(model, agent, PassThroughMask()), recorder);

        await ports.Model.InvokeAsync(ModelRequest("shared"));
        await ports.Agent.RunAsync(new AiNodeAgentRequest(Call("shared"), "model-a", "sys", [],
            [], null, 1, false));

        var replays = store.Writes.Where(static w => w.EventType == AiExecutionEventTypes.ModelCall)
            .Select(static w =>
            {
                using var doc = JsonDocument.Parse(w.PayloadJson);
                var r = doc.RootElement.GetProperty("replay");
                return (Source: r.GetProperty("source").GetString(), Index: r.GetProperty("callIndex").GetInt32(),
                    Content: r.GetProperty("responseContent").GetString());
            })
            .ToList();
        Assert.Equal(2, replays.Count);
        Assert.Contains(("model", 0, "模型结果"), replays);
        Assert.Contains(("agent", 0, "智能体结果"), replays);
    }

    [Fact]
    public async Task 工具成功与异常均应写replay结果且异常原样抛出()
    {
        var store = new ListEventStore();
        var recorder = CreateRecorder(store);
        var tool = Substitute.For<IAiToolInvoker>();
        var originalFailure = new AiWorkflowExecutionException("NODE_TIMEOUT", "工具超时");
        tool.InvokeAsync(Arg.Any<AiToolInvokeRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                if (call.Arg<AiToolInvokeRequest>().Name == "fail_tool")
                {
                    return Task.FromException<AiToolInvokeResult>(originalFailure);
                }

                return Task.FromResult(new AiToolInvokeResult("{\"hits\":3}"));
            });
        var ports = AiEventRecordingPorts.Wrap(CreateBasePorts(null, null, PassThroughMask(), tool), recorder);

        var ok = await ports.Tool.InvokeAsync(new AiToolInvokeRequest(Call("t1"), "ok_tool", "{}"));
        Assert.Equal("{\"hits\":3}", ok.Content);
        var caught = await Assert.ThrowsAsync<AiWorkflowExecutionException>(() =>
            ports.Tool.InvokeAsync(new AiToolInvokeRequest(Call("t2"), "fail_tool", "{}")));
        Assert.Same(originalFailure, caught);

        var results = store.Writes.Where(static w => w.EventType == AiExecutionEventTypes.ToolResult).ToList();
        Assert.Equal(2, results.Count);
        using var okPayload = JsonDocument.Parse(results[0].PayloadJson);
        Assert.Equal("{\"hits\":3}", okPayload.RootElement.GetProperty("replay").GetProperty("content").GetString());
        Assert.Equal(64, okPayload.RootElement.GetProperty("replay").GetProperty("contentDigest").GetString()!.Length);
        using var failPayload = JsonDocument.Parse(results[1].PayloadJson);
        var failReplay = failPayload.RootElement.GetProperty("replay");
        Assert.Equal("NODE_TIMEOUT", failReplay.GetProperty("errorCode").GetString());
        Assert.Equal("工具超时", failReplay.GetProperty("content").GetString());
    }

    [Fact]
    public async Task 重试通知应持久化为nodeRetry事件并包含必要字段()
    {
        var store = new ListEventStore();
        var recorder = CreateRecorder(store);

        await recorder.NodeRetryAsync(new AiNodeRetryNotice(7, "m", AiNodeTypes.Llm, 2, "NODE_TIMEOUT", 300));

        var write = Assert.Single(store.Writes);
        Assert.Equal(AiExecutionEventTypes.NodeRetry, write.EventType);
        using var payload = JsonDocument.Parse(write.PayloadJson);
        Assert.Equal("m", payload.RootElement.GetProperty("nodeId").GetString());
        Assert.Equal(2, payload.RootElement.GetProperty("attempt").GetInt32());
        Assert.Equal("NODE_TIMEOUT", payload.RootElement.GetProperty("errorCode").GetString());
        Assert.Equal(300, payload.RootElement.GetProperty("delayMs").GetInt32());
    }

    [Fact]
    public async Task 录制端口驱动真实调度器应命中正文且真实模型零调用()
    {
        var realModel = Substitute.For<IAiNodeModelInvoker>();
        var records = new[]
        {
            new AiReplayRecordedCall("m", AiReplayCallKinds.Model, 0, null, "recorded-key", "录制模型正文")
        };
        var ports = AiReplayPorts.WrapRecorded(CreateBasePorts(realModel, null, PassThroughMask()), records);

        var result = await new AiWorkflowRunner(Options.Create(new AiOrchestrationOptions()),
            AiNodeHandlerSet.CreateDefault(), TimeProvider.System, NullLogger<AiNodeExecutionContext>.Instance,
            Substitute.For<MudAdmin.Modules.AiOrchestration.Application.Ports.IAiWorkflowRunStore>()).ExecuteAsync(
            LlmWorkflow(), RunRequest(), ports);

        Assert.Equal(AiWorkflowRunStatuses.Succeeded, result.Status);
        Assert.Equal("录制模型正文", result.Canvas.FinalOutput?.Content);
        await realModel.DidNotReceiveWithAnyArgs().InvokeAsync(default!, default);
    }

    [Fact]
    public async Task 录制缺失或截断经调度器应收敛为回放缺失错误且绝不回落真实模型()
    {
        var realModel = Substitute.For<IAiNodeModelInvoker>();
        realModel.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeModelResult("不应触达", null, 1, 1, "model-a", null, false));
        var basePorts = CreateBasePorts(realModel, null, PassThroughMask());
        var runner = new AiWorkflowRunner(Options.Create(new AiOrchestrationOptions()),
            AiNodeHandlerSet.CreateDefault(), TimeProvider.System, NullLogger<AiNodeExecutionContext>.Instance,
            Substitute.For<MudAdmin.Modules.AiOrchestration.Application.Ports.IAiWorkflowRunStore>());

        var missing = await runner.ExecuteAsync(LlmWorkflow(), RunRequest(),
            AiReplayPorts.WrapRecorded(basePorts, Array.Empty<AiReplayRecordedCall>()));
        Assert.Equal(AiWorkflowRunStatuses.Failed, missing.Status);
        Assert.Equal(AiOrchestrationRunCodes.ReplayRecordMissing, missing.ErrorCode);

        var truncatedPorts = AiReplayPorts.WrapRecorded(basePorts,
            [new AiReplayRecordedCall("m", AiReplayCallKinds.Model, 0, null, null, "半截", Truncated: true)]);
        var truncated = await runner.ExecuteAsync(LlmWorkflow(), RunRequest(), truncatedPorts);
        Assert.Equal(AiWorkflowRunStatuses.Failed, truncated.Status);
        Assert.Equal(AiOrchestrationRunCodes.ReplayRecordMissing, truncated.ErrorCode);

        await realModel.DidNotReceiveWithAnyArgs().InvokeAsync(default!, default);
    }

    [Fact]
    public async Task 模型异常应写带错误码的replay载荷并原样抛出()
    {
        var store = new ListEventStore();
        var recorder = CreateRecorder(store);
        var model = Substitute.For<IAiNodeModelInvoker>();
        var failure = new AiChatException("MODEL_TIMEOUT", "模型超时");
        model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<AiNodeModelResult>(failure));
        var ports = AiEventRecordingPorts.Wrap(CreateBasePorts(model, null, PassThroughMask()), recorder);

        var caught = await Assert.ThrowsAsync<AiChatException>(() => ports.Model.InvokeAsync(ModelRequest("m")));
        Assert.Same(failure, caught);

        using var payload = JsonDocument.Parse(store.Writes.Single(w => w.EventType == AiExecutionEventTypes.ModelCall).PayloadJson);
        var replay = payload.RootElement.GetProperty("replay");
        Assert.True(replay.GetProperty("failed").GetBoolean());
        Assert.Equal("MODEL_TIMEOUT", replay.GetProperty("errorCode").GetString());
        Assert.Equal("模型超时", replay.GetProperty("responseContent").GetString());
    }

    [Fact]
    public async Task 回放失败录制应按源错误码抛错而不是把错误正文当成功结果()
    {
        var ports = AiReplayPorts.WrapRecorded(CreateBasePorts(null, null, PassThroughMask()),
        [
            new AiReplayRecordedCall("m", AiReplayCallKinds.Model, 0, null, "model-a", "模型不可用",
                ErrorCode: "MODEL_UNAVAILABLE"),
            new AiReplayRecordedCall("t", AiReplayCallKinds.Tool, 0, "search_doc", null, "工具被拒",
                ErrorCode: "TOOL_FORBIDDEN")
        ]);

        var modelFailure = await Assert.ThrowsAsync<AiReplayRecordedFailureException>(
            () => ports.Model.InvokeAsync(ModelRequest("m")));
        Assert.Equal("MODEL_UNAVAILABLE", modelFailure.ErrorCode);
        Assert.Equal("模型不可用", modelFailure.Message);

        var toolFailure = await Assert.ThrowsAsync<AiReplayRecordedFailureException>(
            () => ports.Tool.InvokeAsync(new AiToolInvokeRequest(Call("t"), "search_doc", "{}")));
        Assert.Equal("TOOL_FORBIDDEN", toolFailure.ErrorCode);
    }

    [Fact]
    public async Task 调度器消费失败录制应收敛为源运行错误码且不触达真实模型()
    {
        var realModel = Substitute.For<IAiNodeModelInvoker>();
        var ports = AiReplayPorts.WrapRecorded(CreateBasePorts(realModel, null, PassThroughMask()),
        [
            new AiReplayRecordedCall("m", AiReplayCallKinds.Model, 0, null, "model-a", "模型预算耗尽",
                ErrorCode: "QUOTA_EXCEEDED")
        ]);

        var result = await new AiWorkflowRunner(Options.Create(new AiOrchestrationOptions()),
            AiNodeHandlerSet.CreateDefault(), TimeProvider.System, NullLogger<AiNodeExecutionContext>.Instance,
            Substitute.For<MudAdmin.Modules.AiOrchestration.Application.Ports.IAiWorkflowRunStore>()).ExecuteAsync(
            LlmWorkflow(), RunRequest(), ports);

        Assert.Equal(AiWorkflowRunStatuses.Failed, result.Status);
        Assert.Equal("QUOTA_EXCEEDED", result.ErrorCode);
        await realModel.DidNotReceiveWithAnyArgs().InvokeAsync(default!, default);
    }

    [Fact]
    public async Task recorded回放应按契约透传检索等非外部副作用端口()
    {
        var retrieval = Substitute.For<IKnowledgeRetriever>();
        var quota = Substitute.For<IAiNodeQuotaPort>();
        var mask = PassThroughMask();
        var binder = Substitute.For<IAiCitationBinder>();
        var basePorts = CreateBasePorts(null, null, mask) with
        {
            Retrieval = retrieval,
            Quota = quota,
            CitationBinder = binder
        };

        var ports = AiReplayPorts.WrapRecorded(basePorts, []);

        Assert.Same(retrieval, ports.Retrieval);
        Assert.Same(quota, ports.Quota);
        Assert.Same(mask, ports.Mask);
        Assert.Same(binder, ports.CitationBinder);
    }

    private static AiNodeModelRequest ModelRequest(string nodeId)
        => new(Call(nodeId), "model-a", "系统指令", [new AiNodeChatMessage("user", "问题")], null, null, 100);

    private static AiNodeCallContext Call(string nodeId)
        => new(7, "run-key", 1, 2, "session", nodeId, AiNodeTypes.Llm, "chat");

    private static AiWorkflowRunRequest RunRequest()
        => new(7, "run-key", "chat", 1, 2, null, 42, "tester", "hi", null, [],
            new AiAgentKnowledgeConfig(), 50, 0);

    private static AiCompiledWorkflow LlmWorkflow()
        => _compiler.BuildExecutable(new AiWorkflowDsl(AiWorkflowDsl.SupportedSchemaVersion,
        [
            new AiWorkflowNode("b", AiNodeTypes.Begin, "b"),
            new AiWorkflowNode("m", AiNodeTypes.Llm, "m",
                JsonElement.Parse("{\"modelKey\":\"model-a\",\"systemInstruction\":\"s\"}")),
            new AiWorkflowNode("end", AiNodeTypes.Message, "end",
                JsonElement.Parse("{\"template\":\"{{m.content}}\",\"terminal\":true}"))
        ],
        [
            new AiWorkflowEdge("b", "m", AiEdgeKinds.Sequential),
            new AiWorkflowEdge("m", "end", AiEdgeKinds.Sequential)
        ]));

    private static IAiNodeContentMaskPort PassThroughMask()
    {
        var mask = Substitute.For<IAiNodeContentMaskPort>();
        mask.MaskAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<string>()));
        return mask;
    }

    private static AiNodePorts CreateBasePorts(IAiNodeModelInvoker? model, IAiNodeAgentRunner? agent,
        IAiNodeContentMaskPort mask, IAiToolInvoker? tool = null)
    {
        var quota = Substitute.For<IAiNodeQuotaPort>();
        quota.ReserveAsync(Arg.Any<AiNodeQuotaRequest>(), Arg.Any<CancellationToken>())
            .Returns(new AiNodeQuotaLease("lease-1", "model-a", 10));
        return new AiNodePorts(model ?? Substitute.For<IAiNodeModelInvoker>(),
            agent ?? Substitute.For<IAiNodeAgentRunner>(),
            tool ?? Substitute.For<IAiToolInvoker>(),
            Substitute.For<IKnowledgeRetriever>(), quota, mask);
    }

    private static AiWorkflowRunRecorder CreateRecorder(IExecutionEventStore store)
        => new(Substitute.For<IAiWorkflowCheckpointStore>(), Substitute.For<IAiWorkflowRunStore>(),
            store, TimeProvider.System, NullLogger<AiWorkflowRunRecorder>.Instance, runId: 7, leaseSeconds: 120);

    private static string Sha256Hex(string text)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private sealed class ListEventStore : IExecutionEventStore
    {
        public List<AiExecutionEventWrite> Writes { get; } = [];

        public Task<long> AppendAsync(AiExecutionEventWrite write, CancellationToken ct = default)
        {
            Writes.Add(write);
            return Task.FromResult((long)Writes.Count);
        }

        public Task<IReadOnlyList<AiExecutionEventRow>> ListByRunAsync(long runId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AiExecutionEventRow>>([]);

        public Task<IReadOnlyList<AiExecutionEventRow>> ListByRunAfterAsync(long runId, long afterSeq,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AiExecutionEventRow>>([]);
    }
}
