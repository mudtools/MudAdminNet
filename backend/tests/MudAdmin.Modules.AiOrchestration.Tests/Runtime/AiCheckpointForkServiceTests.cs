using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Components.Nodes;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.Modules.AiOrchestration.Dsl;
using MudAdmin.Modules.AiOrchestration.Persistence;
using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.Modules.AiOrchestration.Runtime.Eval;
using MudAdmin.Modules.AiOrchestration.Runtime.Lifecycle;
using MudAdmin.SharedKernel.Serialization;

using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MudAdmin.Modules.AiOrchestration.Tests.Runtime;

/// <summary>检查点摘要读取与受控分叉：归属/三元组/挂起/覆盖校验、后台独立推进与原运行只读隔离。</summary>
public class AiCheckpointForkServiceTests
{
    private const long SourceRunId = 100;
    private const long SourceCheckpointId = 500;
    private const long OwnerUserId = 9;

    private static readonly AiWorkflowCompiler _compiler = AiWorkflowCompilerForTest.Create();

    [Fact]
    public async Task 检查点摘要应返回状态与计数且不暴露画布正文()
    {
        var harness = new ForkHarness();
        var suspendedCanvas = harness.Canvas.Clone();
        suspendedCanvas.PendingSuspend = new AiNodeSuspend(SourceRunId, "orig-key", "m", AiNodeTypes.Llm,
            AiOrchestrationRunCodes.ApprovalAction, null, null, [], "待审批");
        harness.CheckpointStore.Seed(NewCheckpointRow(501, 3, suspendedCanvas.ToJson()));

        var list = await harness.CreateService(OwnerUserId).ListCheckpointsAsync(SourceRunId);

        Assert.Equal(2, list.Count);
        Assert.Equal("completed", list[0].Status);
        Assert.Equal("suspended", list[1].Status);
        Assert.Equal(harness.Canvas.UsedNodes, list[0].UsedNodes);
        Assert.Equal(SourceCheckpointId, list[0].CheckpointId);
        var json = JsonSerializer.Serialize(list, JsonDefaults.Web);
        Assert.DoesNotContain("secret-output", json, StringComparison.Ordinal);
        Assert.DoesNotContain("stateJson", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task 非归属人非管理员不可查看检查点也不可分叉()
    {
        var harness = new ForkHarness();

        var listError = await Assert.ThrowsAsync<AiCheckpointForkException>(() =>
            harness.CreateService(OwnerUserId + 1).ListCheckpointsAsync(SourceRunId));
        Assert.Equal(AiCheckpointForkException.Forbidden, listError.Code);

        var forkError = await Assert.ThrowsAsync<AiCheckpointForkException>(() =>
            harness.CreateService(OwnerUserId + 1).PrepareForkAsync(ValidRequest()));
        Assert.Equal(AiCheckpointForkException.Forbidden, forkError.Code);

        var adminList = await harness.CreateService(OwnerUserId + 1, isAdmin: true).ListCheckpointsAsync(SourceRunId);
        Assert.Single(adminList);
    }

    [Fact]
    public async Task 原运行与检查点归属或存在性校验失败应拒绝()
    {
        var harness = new ForkHarness();
        var missingRun = await Assert.ThrowsAsync<AiCheckpointForkException>(() =>
            harness.CreateService().PrepareForkAsync(ValidRequest() with { RunId = SourceRunId + 99 }));
        Assert.Equal(AiCheckpointForkException.RunNotFound, missingRun.Code);

        var otherRunCheckpoint = await Assert.ThrowsAsync<AiCheckpointForkException>(() =>
            harness.CreateService().PrepareForkAsync(ValidRequest() with { CheckpointId = SourceCheckpointId + 88 }));
        Assert.Equal(AiCheckpointForkException.CheckpointNotFound, otherRunCheckpoint.Code);
    }

    [Theory]
    [InlineData("wrong-hash", 1, AiWorkflowDslCodec.CompilerVersion)]
    [InlineData("same", 99, AiWorkflowDslCodec.CompilerVersion)]
    [InlineData("same", 1, "0.0.0-old")]
    public async Task 检查点三元组与当前编译结果不一致应拒绝(string hashMode, int schemaVersion, string compilerVersion)
    {
        var harness = new ForkHarness();
        var hash = hashMode == "same" ? harness.Compiled.SemanticHash : hashMode;
        harness.CheckpointStore.Seed(NewCheckpointRow(SourceCheckpointId, 2, harness.Canvas.ToJson(), hash,
            schemaVersion, compilerVersion), replace: true);

        var ex = await Assert.ThrowsAsync<AiCheckpointForkException>(() =>
            harness.CreateService().PrepareForkAsync(ValidRequest()));

        Assert.Equal(AiCheckpointForkException.TripleMismatch, ex.Code);
    }

    [Fact]
    public async Task 检查点节点不在当前图或处于挂起态应拒绝()
    {
        var harness = new ForkHarness();
        harness.CheckpointStore.Seed(NewCheckpointRow(SourceCheckpointId, 2, harness.Canvas.ToJson(), nodeId: "gone"),
            replace: true);
        var missingNode = await Assert.ThrowsAsync<AiCheckpointForkException>(() =>
            harness.CreateService().PrepareForkAsync(ValidRequest()));
        Assert.Equal(AiCheckpointForkException.NodeMissing, missingNode.Code);

        var suspendCanvas = harness.Canvas.Clone();
        suspendCanvas.PendingSuspend = new AiNodeSuspend(SourceRunId, "orig-key", "v", AiNodeTypes.UserFillUp,
            AiOrchestrationRunCodes.UserFillUpAction, null, null, [], "待填表");
        harness.CheckpointStore.Seed(NewCheckpointRow(SourceCheckpointId, 2, suspendCanvas.ToJson()), replace: true);
        var suspended = await Assert.ThrowsAsync<AiCheckpointForkException>(() =>
            harness.CreateService().PrepareForkAsync(ValidRequest()));
        Assert.Equal(AiCheckpointForkException.CheckpointSuspended, suspended.Code);
    }

    [Fact]
    public async Task 未声明变量或未完成功能节点输出覆盖与runKey冲突应拒绝()
    {
        var harness = new ForkHarness();

        var variableEx = await Assert.ThrowsAsync<AiCheckpointForkException>(() =>
            harness.CreateService().PrepareForkAsync(ValidRequest() with
            {
                Variables = new Dictionary<string, JsonElement> { ["unknownVar"] = Json("1") }
            }));
        Assert.Equal(AiCheckpointForkException.VariableInvalid, variableEx.Code);

        var outputEx = await Assert.ThrowsAsync<AiCheckpointForkException>(() =>
            harness.CreateService().PrepareForkAsync(ValidRequest() with
            {
                NodeOutputs = new Dictionary<string, AiReplayNodeOutputOverride>
                {
                    ["m"] = new("尚未执行的节点")
                }
            }));
        Assert.Equal(AiCheckpointForkException.OutputInvalid, outputEx.Code);

        var runKeyEx = await Assert.ThrowsAsync<AiCheckpointForkException>(() =>
            harness.CreateService().PrepareForkAsync(ValidRequest() with { RunKey = "orig-key" }));
        Assert.Equal(AiCheckpointForkException.RunKeyConflict, runKeyEx.Code);
    }

    [Fact]
    public async Task 成功分叉应重置标识写首条审计事件跳过重算并隔离原运行()
    {
        var harness = new ForkHarness();
        var originalStateJson = harness.Canvas.ToJson();
        await harness.EventStore.AppendAsync(new AiExecutionEventWrite(SourceRunId,
            AiExecutionEventTypes.NodeFinished, "v", null, "{}"));
        var capturedPrompts = new List<string>();
        harness.Ports.Model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var text = call.Arg<AiNodeModelRequest>().Messages[^1].Content;
                capturedPrompts.Add(text);
                return new AiNodeModelResult("模型结果:" + text, null, 2, 2, "model-a", null, false);
            });

        var request = ValidRequest() with
        {
            Variables = new Dictionary<string, JsonElement> { ["who"] = Json("\"分叉人\"") },
            NodeOutputs = new Dictionary<string, AiReplayNodeOutputOverride>
            {
                ["v"] = new("覆盖后的变量节点输出")
            },
            RunKey = "fork-run-key-1"
        };
        var prep = await harness.CreateService().PrepareForkAsync(request);

        Assert.NotEqual(SourceRunId, prep.Result.NewRunId);
        Assert.Equal("fork-run-key-1", prep.Result.NewRunKey);
        Assert.Equal(prep.Result.NewRunId, prep.Run.Id);

        var newEventsBefore = await harness.EventStore.ListByRunAsync(prep.Run.Id);
        Assert.Equal(AiExecutionEventTypes.NodeForked, newEventsBefore[0].EventType);

        await harness.CreateService().RunPreparedForkAsync(prep);

        var newRun = await harness.RunStore.GetAsync(prep.Run.Id);
        Assert.NotNull(newRun);
        Assert.Equal(AiWorkflowRunStatuses.Succeeded, newRun!.Status);
        Assert.Equal(AiWorkflowRunSources.Automation, newRun.Source);
        Assert.Null(newRun.SessionId);
        Assert.Equal(SourceCheckpointId, newRun.ForkedFromCheckpointId);
        Assert.Equal(SourceRunId, newRun.ResumeFromRunId);
        Assert.Equal(100, newRun.BudgetNodes);
        Assert.Equal(5000, newRun.BudgetTokens);
        Assert.Equal(4, newRun.UsedNodes);

        Assert.Single(capturedPrompts);
        Assert.Contains("分叉人", capturedPrompts[0], StringComparison.Ordinal);
        Assert.Contains("覆盖后的变量节点输出", capturedPrompts[0], StringComparison.Ordinal);

        var newEvents = await harness.EventStore.ListByRunAsync(prep.Run.Id);
        Assert.Equal(AiExecutionEventTypes.NodeForked, newEvents[0].EventType);
        Assert.Contains(newEvents, static e => e.EventType == AiExecutionEventTypes.Checkpoint);
        Assert.True(harness.CheckpointStore.ListByRun(prep.Run.Id).Count > 0);

        // 原运行状态、检查点与既有事件保持完全不变
        var originalRun = await harness.RunStore.GetAsync(SourceRunId);
        Assert.Equal(AiWorkflowRunStatuses.Running, originalRun!.Status);
        Assert.Equal(2, originalRun.UsedNodes);
        Assert.Equal(originalStateJson, harness.CheckpointStore.ListByRun(SourceRunId).Single().StateJson);
        Assert.Single(harness.CheckpointStore.ListByRun(SourceRunId));
        Assert.Single(await harness.EventStore.ListByRunAsync(SourceRunId));
    }

    [Fact]
    public async Task 后台分叉遇到异常时应兜底收敛Failed而非残留Running()
    {
        var harness = new ForkHarness();
        harness.Ports.Model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("模型不可用"));
        var prep = await harness.CreateService().PrepareForkAsync(ValidRequest());

        await harness.CreateService().RunPreparedForkAsync(prep);

        var newRun = await harness.RunStore.GetAsync(prep.Run.Id);
        Assert.Equal(AiWorkflowRunStatuses.Failed, newRun!.Status);
        Assert.Equal(AiOrchestrationRunCodes.NodeFailed, newRun.ErrorCode);
    }

    private static AiReplayForkRequest ValidRequest() => new(SourceRunId, SourceCheckpointId);

    private static SysAiWorkflowCheckpoint NewCheckpointRow(long id, int cursor, string stateJson,
        string? hash = null, int schemaVersion = AiWorkflowDsl.SupportedSchemaVersion,
        string compilerVersion = AiWorkflowDslCodec.CompilerVersion, string nodeId = "v")
        => new()
        {
            Id = id,
            RunId = SourceRunId,
            NodeId = nodeId,
            Cursor = cursor,
            StateJson = stateJson,
            DslHash = hash ?? _compiler.BuildExecutable(ForkDsl()).SemanticHash,
            WorkflowSchemaVersion = schemaVersion,
            CompilerVersion = compilerVersion,
            CreateTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
        };

    private static AiWorkflowDsl ForkDsl() => new(AiWorkflowDsl.SupportedSchemaVersion,
        [
            new AiWorkflowNode("b", AiNodeTypes.Begin, "b"),
            new AiWorkflowNode("v", AiNodeTypes.Variable, "v",
                Json("{\"assignments\":[{\"name\":\"who\",\"valueTemplate\":\"已更新\",\"type\":\"string\"}]}")),
            new AiWorkflowNode("m", AiNodeTypes.Llm, "m",
                Json("{\"modelKey\":\"model-a\",\"systemInstruction\":\"s\",\"userTemplate\":\"问题={{who}}|上游={{v.content}}\"}")),
            new AiWorkflowNode("end", AiNodeTypes.Message, "end",
                Json("{\"template\":\"{{m.content}}\",\"terminal\":true}"))
        ],
        [
            new AiWorkflowEdge("b", "v", AiEdgeKinds.Sequential),
            new AiWorkflowEdge("v", "m", AiEdgeKinds.Sequential),
            new AiWorkflowEdge("m", "end", AiEdgeKinds.Sequential)
        ],
        new Dictionary<string, AiWorkflowVariable> { ["who"] = new("string", Json("\"默认\"")) });

    private static JsonElement Json(string raw)
        => JsonElement.Parse(raw);

    private sealed class ForkHarness
    {
        public AiCompiledWorkflow Compiled { get; }
        public AiCanvasState Canvas { get; }
        public AiNodePorts Ports { get; set; }
        public MemoryRunStore RunStore { get; } = new();
        public MemoryCheckpointStore CheckpointStore { get; } = new();
        public MemoryEventStore EventStore { get; } = new();
        public IAiOrchestrationRunContextProvider Contexts { get; } = Substitute.For<IAiOrchestrationRunContextProvider>();
        public ICurrentUser CurrentUser { get; } = Substitute.For<ICurrentUser>();

        public ForkHarness()
        {
            var dsl = ForkDsl();
            Compiled = _compiler.BuildExecutable(dsl);
            Canvas = new AiCanvasState
            {
                RunId = SourceRunId,
                RunKey = "orig-key",
                Source = AiWorkflowRunSources.Chat,
                AgentId = 42,
                AgentVersionId = 2,
                SessionId = "session-1",
                UserId = OwnerUserId,
                UserName = "owner",
                Query = "原始问题"
            };
            Canvas.SetVariable("who", Json("\"原值\""));
            Canvas.SetOutput("b", new AiNodeOutput("secret-output"));
            Canvas.MarkCompleted("b");
            Canvas.SetOutput("v", new AiNodeOutput("变量节点原输出"));
            Canvas.MarkCompleted("v");

            RunStore.Seed(new SysAiWorkflowRun
            {
                Id = SourceRunId,
                RunKey = "orig-key",
                Source = AiWorkflowRunSources.Chat,
                SessionId = "session-1",
                AgentId = 42,
                AgentVersionId = 2,
                OrchestrationMode = AiOrchestrationModes.Graph,
                WorkflowDslHash = Compiled.SemanticHash,
                WorkflowSchemaVersion = Compiled.Dsl.SchemaVersion,
                CompilerVersion = AiWorkflowDslCodec.CompilerVersion,
                Status = AiWorkflowRunStatuses.Running,
                BudgetNodes = 100,
                BudgetTokens = 5000,
                UsedNodes = 2,
                StartedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            });
            CheckpointStore.Seed(NewCheckpointRow(SourceCheckpointId, 2, Canvas.ToJson()));
            Ports = CreatePorts();

            CurrentUser.IsAdmin.Returns(false);
            CurrentUser.UserId.Returns(OwnerUserId);

            Contexts.PrepareResumeAsync(Arg.Any<AiOrchestrationRunBinding>(), Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromResult(new AiOrchestrationPreparedRun(42, 2, "session-1", dsl, "model-a",
                    [], null, new AiAgentKnowledgeConfig(), Ports, "原始问题", OwnerUserId, "owner",
                    AiWorkflowRunSources.Chat)));
        }

        public AiCheckpointForkService CreateService(long userId = OwnerUserId, bool isAdmin = false)
        {
            CurrentUser.UserId.Returns(userId);
            CurrentUser.IsAdmin.Returns(isAdmin);
            var ids = Substitute.For<IIdGenerator>();
            ids.NextId().Returns(900001L);
            var options = Options.Create(new AiOrchestrationOptions { MaxConcurrentNodes = 1, LeaseSeconds = 120 });
            var autoRegression = new AiEvalAutoRegressionService(
                Substitute.For<IAiEvalSetStore>(), Substitute.For<IAiEvalCaseStore>(), EventStore,
                CheckpointStore, Options.Create(new AiEvalAutoRegressionOptions()), TimeProvider.System,
                NullLogger<AiEvalAutoRegressionService>.Instance);
            var lifecycle = new AiWorkflowRunLifecycle(RunStore, ids, TimeProvider.System, options,
                new AiWorkflowRunRecorderFactory(CheckpointStore, RunStore, EventStore, TimeProvider.System,
                    NullLoggerFactory.Instance, options),
                autoRegression, NullLogger<AiWorkflowRunLifecycle>.Instance);
            return new AiCheckpointForkService(RunStore, CheckpointStore, EventStore, _compiler,
                new AiWorkflowRunner(Options.Create(new AiOrchestrationOptions { MaxConcurrentNodes = 1 }),
                    AiNodeHandlerSet.CreateDefault(), TimeProvider.System, NullLogger<AiNodeExecutionContext>.Instance,
                    RunStore),
                CurrentUser, Contexts, options,
                Options.Create(new AiReplayOptions { PayloadMaxBytes = 65536 }),
                NullLogger<AiCheckpointForkService>.Instance, lifecycle);
        }

        private static AiNodePorts CreatePorts()
        {
            var model = Substitute.For<IAiNodeModelInvoker>();
            model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
                .Returns(new AiNodeModelResult("默认模型回答", null, 1, 1, "model-a", null, false));
            var quota = Substitute.For<IAiNodeQuotaPort>();
            quota.ReserveAsync(Arg.Any<AiNodeQuotaRequest>(), Arg.Any<CancellationToken>())
                .Returns(new AiNodeQuotaLease("lease-1", "model-a", 10));
            var mask = Substitute.For<IAiNodeContentMaskPort>();
            mask.MaskAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(call => Task.FromResult(call.Arg<string>()));
            return new AiNodePorts(model, Substitute.For<IAiNodeAgentRunner>(),
                Substitute.For<IAiToolInvoker>(), Substitute.For<IKnowledgeRetriever>(), quota, mask);
        }
    }

    private sealed class MemoryRunStore : IAiWorkflowRunStore
    {
        private readonly Dictionary<long, SysAiWorkflowRun> _rows = new();

        public void Seed(SysAiWorkflowRun run) => _rows[run.Id] = run;

        public Task<SysAiWorkflowRun?> GetAsync(long runId, CancellationToken ct = default)
            => Task.FromResult(_rows.GetValueOrDefault(runId));

        public Task<SysAiWorkflowRun?> GetByRunKeyAsync(string runKey, CancellationToken ct = default)
            => Task.FromResult(_rows.Values.FirstOrDefault(r => r.RunKey == runKey));

        public Task<SysAiWorkflowRun> CreateAsync(SysAiWorkflowRun run, CancellationToken ct = default)
        {
            _rows[run.Id] = run;
            return Task.FromResult(run);
        }

        public Task<bool> TryStartAsync(long runId, DateTime nowUtc, TimeSpan lease, CancellationToken ct = default)
        {
            var row = _rows[runId];
            if (row.Status != AiWorkflowRunStatuses.Pending)
            {
                return Task.FromResult(false);
            }

            row.Status = AiWorkflowRunStatuses.Running;
            row.StartedAt = nowUtc;
            row.LeaseExpireAt = nowUtc.Add(lease);
            return Task.FromResult(true);
        }

        public Task<bool> TryResumeAsync(long runId, DateTime nowUtc, TimeSpan lease, CancellationToken ct = default)
            => Task.FromResult(false);

        public Task<bool> TryCancelAsync(long runId, DateTime nowUtc, CancellationToken ct = default)
        {
            var row = _rows.GetValueOrDefault(runId);
            if (row is null || row.Status is not (AiWorkflowRunStatuses.Running
                    or AiWorkflowRunStatuses.WaitingForUser))
            {
                return Task.FromResult(false);
            }

            row.Status = AiWorkflowRunStatuses.Cancelled;
            row.ErrorCode = AiOrchestrationRunCodes.ExecutionCancelled;
            row.FinishedAt = nowUtc;
            row.LeaseExpireAt = null;
            return Task.FromResult(true);
        }

        public Task RenewLeaseAsync(long runId, DateTime nowUtc, TimeSpan lease, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<bool> SuspendAsync(long runId, string nodeId, long checkpointId, int usedNodes, int usedTokens,
            string? failedNodesJson, DateTime nowUtc, CancellationToken ct = default)
            => Task.FromResult(false);

        public Task<bool> CompleteAsync(long runId, string status, string? errorCode, string? errorMessage,
            int usedNodes, int usedTokens, string? failedNodesJson, DateTime finishedAtUtc,
            CancellationToken ct = default)
        {
            var row = _rows[runId];
            if (!SysAiWorkflowRun.IsValidTransition(row.Status, status))
            {
                return Task.FromResult(false);
            }

            row.Status = status;
            row.ErrorCode = errorCode;
            row.ErrorMessage = errorMessage;
            row.UsedNodes = usedNodes;
            row.UsedTokens = usedTokens;
            row.FailedNodesJson = failedNodesJson;
            row.FinishedAt = finishedAtUtc;
            return Task.FromResult(true);
        }

        public Task<IReadOnlyList<SysAiWorkflowRun>> ListBySessionIdAsync(string sessionId, int limit,
            CancellationToken ct = default) => Task.FromResult<IReadOnlyList<SysAiWorkflowRun>>([]);

        public Task<IReadOnlyList<SysAiWorkflowRun>> ListByAgentAsync(long agentId, int limit,
            CancellationToken ct = default) => Task.FromResult<IReadOnlyList<SysAiWorkflowRun>>([]);

        public Task<IReadOnlyList<SysAiWorkflowRun>> ListExpiredRunningAsync(DateTime nowUtc, int limit,
            CancellationToken ct = default) => Task.FromResult<IReadOnlyList<SysAiWorkflowRun>>([]);
    }

    private sealed class MemoryCheckpointStore : IAiWorkflowCheckpointStore
    {
        private readonly List<SysAiWorkflowCheckpoint> _rows = [];

        public void Seed(SysAiWorkflowCheckpoint row, bool replace = false)
        {
            if (replace)
            {
                _rows.RemoveAll(item => item.Id == row.Id);
            }

            _rows.Add(row);
        }

        public List<SysAiWorkflowCheckpoint> ListByRun(long runId)
            => _rows.Where(r => r.RunId == runId).OrderBy(r => r.Cursor).ThenBy(r => r.Id).ToList();

        public Task<long> AppendAsync(SysAiWorkflowCheckpoint checkpoint, CancellationToken ct = default)
        {
            if (checkpoint.Id == 0)
            {
                checkpoint.Id = 800000 + _rows.Count + 1;
            }

            _rows.Add(checkpoint);
            return Task.FromResult(checkpoint.Id);
        }

        public Task<SysAiWorkflowCheckpoint?> GetLatestAsync(long runId, CancellationToken ct = default)
            => Task.FromResult(ListByRun(runId).LastOrDefault());

        public Task<IReadOnlyList<SysAiWorkflowCheckpoint>> ListByRunAsync(long runId,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<SysAiWorkflowCheckpoint>>(ListByRun(runId));
    }

    private sealed class MemoryEventStore : IExecutionEventStore
    {
        private readonly Dictionary<long, List<AiExecutionEventRow>> _rows = new();

        public Task<long> AppendAsync(AiExecutionEventWrite write, CancellationToken ct = default)
        {
            if (!_rows.TryGetValue(write.RunId, out var list))
            {
                list = [];
                _rows[write.RunId] = list;
            }

            var seq = list.Count + 1;
            list.Add(new AiExecutionEventRow(seq, seq, write.ParentEventId, write.EventType, write.NodeId,
                write.PayloadJson, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
            return Task.FromResult((long)seq);
        }

        public Task<IReadOnlyList<AiExecutionEventRow>> ListByRunAsync(long runId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AiExecutionEventRow>>(_rows.GetValueOrDefault(runId) ?? []);

        public Task<IReadOnlyList<AiExecutionEventRow>> ListByRunAfterAsync(long runId, long afterSeq,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<AiExecutionEventRow>>(_rows.GetValueOrDefault(runId)
                ?.Where(r => r.Seq > afterSeq).ToList() ?? []);
    }
}
