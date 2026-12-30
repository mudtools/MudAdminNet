using System.Runtime.CompilerServices;
using System.Text.Json;

using Microsoft.Data.Sqlite;

using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using MudAdmin.Api.Composition;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Components.Nodes;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.Persistence.FreeSql.Persistence;
using NSubstitute;

using Xunit.Abstractions;

namespace MudAdmin.IntegrationTests.AI;

/// <summary>
/// 编排挂起/恢复端到端（免装数据库）：真实 sys_ai_workflow_run / sys_ai_workflow_checkpoint 映射 +
/// 检查点持久化观察者 + graph 分流入口，覆盖流帧待办、快照重放、续跑收口与重复提交单飞。
/// </summary>
[Trait("Category", "Component")]
public sealed class AiOrchestrationResumeSQLiteTests : IAsyncLifetime
{
    private const string AnswerFinalPhase = "answer_final";

    private readonly ITestOutputHelper _output;
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"mudadmin_orchestration_resume_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;
    private IAiWorkflowRunStore _runs = null!;
    private IAiWorkflowCheckpointStore _checkpoints = null!;
    private IAiOrchestrationRunner _runner = null!;
    private IAiOrchestrationRunContextProvider _contexts = null!;

    public AiOrchestrationResumeSQLiteTests(ITestOutputHelper output) => _output = output;

    public Task InitializeAsync()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FreeSql:Provider"] = "sqlite",
                ["FreeSql:ConnectionString"] = $"Data Source={_dbPath}",
                ["Encryption:Enabled"] = "false",
                ["Ai:Orchestration:Enabled"] = "true",
                ["Ai:Orchestration:NodeTimeoutSeconds"] = "10",
                ["Ai:Orchestration:LeaseSeconds"] = "30"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddMudAdminInfrastructure(configuration);
        services.AddMudAdminAiOrchestrationModule(configuration);

        _contexts = Substitute.For<IAiOrchestrationRunContextProvider>();
        services.AddSingleton(_contexts);

        _provider = services.BuildServiceProvider();
        var fsql = _provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        fsql.CodeFirst.SyncStructure<SysAiWorkflowRun>();
        fsql.CodeFirst.SyncStructure<SysAiWorkflowCheckpoint>();
        fsql.CodeFirst.SyncStructure<SysAiExecutionEvent>();
        _runs = _provider.GetRequiredService<IAiWorkflowRunStore>();
        _checkpoints = _provider.GetRequiredService<IAiWorkflowCheckpointStore>();
        _runner = _provider.GetRequiredService<IAiOrchestrationRunner>();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (_provider is not null)
        {
            await _provider.DisposeAsync();
        }

        SqliteConnection.ClearAllPools();
        try
        {
            File.Delete(_dbPath);
        }
        catch (IOException ex)
        {
            _output.WriteLine($"临时库文件未能删除：{ex.Message}");
        }
    }

    [Fact]
    public async Task 填表挂起应落库并可按快照续跑至成功()
    {
        var dsl = FillUpGraph();
        var ports = CreatePorts();
        var prepared = Prepared(dsl, ports);
        _contexts.PrepareResumeAsync(Arg.Any<AiOrchestrationRunBinding>(), Arg.Any<CancellationToken>())
            .Returns(prepared);

        var dispatch = await _runner.TryDispatchStreamAsync(
            new AiChatRequest("session-1", []), prepared);
        Assert.NotNull(dispatch);

        var frames = new List<AiChatStreamChunk>();
        await foreach (var chunk in dispatch!.Stream)
        {
            frames.Add(chunk);
        }

        var phases = frames.Select(static frame => frame.Phase).ToList();
        Assert.True(phases.Contains(AiChatStreamPhases.WaitingUser),
            string.Join(" | ", frames.Select(frame => $"{frame.Phase}:{frame.PhaseText}:{frame.Delta}")));
        Assert.DoesNotContain(AnswerFinalPhase, phases);

        var timeline = await _runs.ListBySessionIdAsync("session-1", 20);
        var run = Assert.Single(timeline);
        Assert.Equal(AiWorkflowRunStatuses.WaitingForUser, run.Status);
        Assert.Equal("f", run.CurrentNodeId);

        var checkpointsAfterSuspend = await _checkpoints.ListByRunAsync(run.Id);
        Assert.NotEmpty(checkpointsAfterSuspend);
        Assert.True(checkpointsAfterSuspend.Any(row => row.StateJson.Contains("pendingSuspend", StringComparison.Ordinal)),
            string.Join(" || ", checkpointsAfterSuspend.Select(row => $"cursor={row.Cursor} node={row.NodeId} state={row.StateJson}")));

        var snapshot = await _runner.GetPendingSnapshotAsync(run.Id);
        Assert.NotNull(snapshot);
        Assert.Equal(run.RunKey, snapshot!.RunKey);
        Assert.Equal("f", snapshot.NodeId);
        Assert.Equal(AiOrchestrationRunCodes.UserFillUpAction, snapshot.ActionKind);
        Assert.Contains("email", snapshot.RequiredFields);

        var resumed = await _runner.ResumeAsync(
            run.Id, new AiOrchestrationResumeRequest(run.RunKey, Payload("{\"email\":\"a@b.com\"}")));

        Assert.True(resumed.Advanced);
        Assert.Equal(AiWorkflowRunStatuses.Succeeded, resumed.Status);
        var finished = await _runs.GetAsync(run.Id);
        Assert.Equal(AiWorkflowRunStatuses.Succeeded, finished!.Status);
        Assert.True(finished.FinishedAt is not null);

        var duplicate = await _runner.ResumeAsync(
            run.Id, new AiOrchestrationResumeRequest(run.RunKey, Payload("{\"email\":\"a@b.com\"}")));
        Assert.False(duplicate.Advanced);
        Assert.Equal(AiWorkflowRunStatuses.Succeeded, duplicate.Status);

        var checkpointsAfterResume = await _checkpoints.ListByRunAsync(run.Id);
        var dump = string.Join(" || ",
            checkpointsAfterResume.Select(row => $"cursor={row.Cursor} node={row.NodeId} state={row.StateJson}"));
        Assert.True(checkpointsAfterResume.Count > checkpointsAfterSuspend.Count, dump);
        Assert.True(
            checkpointsAfterResume.Any(row => !row.StateJson.Contains("pendingSuspend", StringComparison.Ordinal) && row.Cursor >= 2),
            dump);
    }

    [Fact]
    public async Task 消费端断开不应写入终态()
    {
        var dsl = new AiWorkflowDsl(AiWorkflowDsl.SupportedSchemaVersion,
        [
            new AiWorkflowNode("b", AiNodeTypes.Begin, "b-开始"),
            new AiWorkflowNode("m", AiNodeTypes.Message, "m-消息",
                Params("""{"template":"ok","terminal":true}""")),
            new AiWorkflowNode("llm", AiNodeTypes.Llm, "llm-模型",
                Params("""{"modelKey":"model-a","systemInstruction":"测试"}"""))
        ],
        [
            new AiWorkflowEdge("b", "llm", AiEdgeKinds.Sequential),
            new AiWorkflowEdge("llm", "m", AiEdgeKinds.Sequential)
        ]);
        var ports = CreatePorts(modelDelayMs: 5000);
        var prepared = Prepared(dsl, ports, "session-disconnect");
        using var cancellation = new CancellationTokenSource();

        var dispatch = await _runner.TryDispatchStreamAsync(
            new AiChatRequest("session-disconnect", []), prepared, cancellation.Token);
        Assert.NotNull(dispatch);

        await Task.Delay(300);
        cancellation.Cancel();

        // 消费端提前退出：枚举应以取消收场，生产端随之联动停止
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in dispatch!.Stream)
            {
            }
        });

        await Task.Delay(500);
        var run = Assert.Single(await _runs.ListBySessionIdAsync("session-disconnect", 20));
        Assert.Equal(AiWorkflowRunStatuses.Running, run.Status);
        Assert.Null(run.FinishedAt);
    }

    /// <summary>模型流式端口：可选延迟后产出正文与用量帧；取消时沿迭代器抛出。</summary>
    private static async IAsyncEnumerable<AiNodeStreamFrame> ModelStreamAsync(
        int delayMs, [EnumeratorCancellation] CancellationToken ct)
    {
        if (delayMs > 0)
        {
            await Task.Delay(delayMs, ct).ConfigureAwait(false);
        }

        yield return new AiNodeStreamFrame("模型回答");
        yield return new AiNodeStreamFrame(string.Empty, Done: true, Usage: new AiNodeUsage(10, 5));
    }

    private static AiWorkflowDsl FillUpGraph()
        => new(AiWorkflowDsl.SupportedSchemaVersion,
        [
            new AiWorkflowNode("b", AiNodeTypes.Begin, "b-开始"),
            new AiWorkflowNode("f", AiNodeTypes.UserFillUp, "f-填表",
                Params("""{"formTitle":"补充信息","requiredFields":["email"]}""")),
            new AiWorkflowNode("m", AiNodeTypes.Message, "m-消息",
                Params("""{"template":"ok","terminal":true}"""))
        ],
        [
            new AiWorkflowEdge("b", "f", AiEdgeKinds.Sequential),
            new AiWorkflowEdge("f", "m", AiEdgeKinds.Sequential)
        ]);

    private static AiOrchestrationPreparedRun Prepared(AiWorkflowDsl dsl, AiNodePorts ports,
        string sessionId = "session-1")
        => new(42, 2, sessionId, dsl, "model-a", [], null, new AiAgentKnowledgeConfig(),
            ports, "hi", 7, "tester", AiWorkflowRunSources.Chat);

    private static JsonElement Payload(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static JsonElement Params(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static AiNodePorts CreatePorts(int modelDelayMs = 0)
    {
        var model = Substitute.For<IAiNodeModelInvoker>();
        if (modelDelayMs > 0)
        {
            model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
                .Returns(async call =>
                {
                    await Task.Delay(modelDelayMs, call.Arg<CancellationToken>()).ConfigureAwait(false);
                    return new AiNodeModelResult("模型回答", "推理", 10, 5, "model-a", null, false);
                });
        }
        else
        {
            model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
                .Returns(new AiNodeModelResult("模型回答", "推理", 10, 5, "model-a", null, false));
        }

        // Llm→terminal Message 形态启用延迟流式，端口调用走 OpenStreamAsync。
        model.OpenStreamAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => ModelStreamAsync(modelDelayMs, call.Arg<CancellationToken>()));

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
}
