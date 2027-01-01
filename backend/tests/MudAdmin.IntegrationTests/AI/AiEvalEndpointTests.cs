using System.Diagnostics;
using System.Text.Json;

using Microsoft.Data.Sqlite;

using FreeSql;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using MudAdmin.AI.Orchestration;
using MudAdmin.Api.Composition;
using MudAdmin.Api.Contracts.AI;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Persistence;
using MudAdmin.Application.AI.Ports;
using MudAdmin.Modules.AiOrchestration;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Compile;
using MudAdmin.Modules.AiOrchestration.Controllers;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Dsl;
using MudAdmin.Modules.AiOrchestration.Dtos;
using MudAdmin.Modules.AiOrchestration.Persistence;
using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.Modules.AiOrchestration.Runtime.Eval;
using MudAdmin.Modules.AiOrchestration.Runtime.Lifecycle;
using MudAdmin.Modules.AiOrchestration.Runtime.Replay;
using MudAdmin.Persistence.FreeSql.Persistence;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Web;

using NSubstitute;

namespace MudAdmin.IntegrationTests.AI;

/// <summary>
/// 评测端点行为用例（免装数据库）：真实 SQLite 存储 + 控制器直调，守护列表/详情归属可见性、
/// 由轨迹创建评测集、批跑聚合报告解析与回放时间线/diff 只读口径。
/// </summary>
[Trait("Category", "Integration")]
public sealed class AiEvalEndpointTests : IAsyncLifetime
{
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"mudadmin_eval_endpoint_{Guid.NewGuid():N}.db");
    private ServiceProvider? _provider;
    private IFreeSql _fsql = null!;
    private IAiEvalSetStore _sets = null!;
    private IAiEvalCaseStore _cases = null!;
    private IAiEvalRunStore _runs = null!;
    private IExecutionEventStore _events = null!;
    private IAiWorkflowRunStore _runStore = null!;

    public Task InitializeAsync()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["FreeSql:Provider"] = "sqlite",
                ["FreeSql:ConnectionString"] = $"Data Source={_dbPath}",
                ["Encryption:Enabled"] = "false",
                [$"{AiReplayOptions.SectionName}:Enabled"] = "true",
                [$"{AiReplayOptions.SectionName}:MaxEvalParallel"] = "2"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddMudAdminInfrastructure(configuration);
        services.AddMudAdminAiOrchestrationModule(configuration);
        // 模块内 TryAdd 兜底之后追加替身：解析单服务时后者覆盖（与宿主 AI 层适配器同口径）
        services.AddScoped<IAiEvalExecutionPort, FakeEvalExecutor>();
        services.AddScoped<IAiNodeModelInvoker, FakeJudgeInvoker>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<ICurrentUser>(_ => new FakeCurrentUser(new LoginUser { UserId = 9 }));
        services.AddSingleton<ContextProviderHolder>();
        services.AddSingleton<IAiOrchestrationRunContextProvider, StubContextProvider>();

        _provider = services.BuildServiceProvider();
        _fsql = _provider.GetRequiredKeyedService<IFreeSql>(FreeSqlConfigurator.FreeSqlRawKey);
        _fsql.CodeFirst.SyncStructure<SysAiEvalSet>();
        _fsql.CodeFirst.SyncStructure<SysAiEvalCase>();
        _fsql.CodeFirst.SyncStructure<SysAiEvalRun>();
        _fsql.CodeFirst.SyncStructure<SysAiExecutionEvent>();
        _fsql.CodeFirst.SyncStructure<SysAiWorkflowRun>();
        _fsql.CodeFirst.SyncStructure<SysAiWorkflowCheckpoint>();
        _sets = _provider.GetRequiredService<IAiEvalSetStore>();
        _cases = _provider.GetRequiredService<IAiEvalCaseStore>();
        _runs = _provider.GetRequiredService<IAiEvalRunStore>();
        _events = _provider.GetRequiredService<IExecutionEventStore>();
        _runStore = _provider.GetRequiredService<IAiWorkflowRunStore>();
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
        catch (IOException)
        {
            // 临时库被占用时忽略：不影响用例结论
        }
    }

    [Fact]
    public async Task 评测集列表应按归属人过滤且超管可见全部()
    {
        await CreateSetAsync(IdSeed(), "我的回归", ownerUserId: 9,
            new DateTime(2026, 3, 2, 0, 0, 0, DateTimeKind.Utc));
        await CreateSetAsync(IdSeed(), "他人回归", ownerUserId: 8,
            new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc));

        var mine = await CreateController(user: 9).Sets(null, CancellationToken.None);
        Assert.True(R.IsSuccess(mine));
        var single = Assert.Single(mine.Data!);
        Assert.Equal("我的回归", single.Name);
        Assert.Equal(9, single.OwnerUserId);

        var all = await CreateController(admin: true).Sets(null, CancellationToken.None);
        Assert.True(R.IsSuccess(all));
        Assert.Equal(2, all.Data!.Count);
        Assert.True(all.Data[0].CreateTime >= all.Data[1].CreateTime);

        var limited = await CreateController(admin: true).Sets(1, CancellationToken.None);
        Assert.True(R.IsSuccess(limited));
        Assert.Single(limited.Data!);
    }

    [Fact]
    public async Task 评测集详情应对不存在与越权返回失败()
    {
        var set = await CreateSetAsync(IdSeed(), "归属", ownerUserId: 9, DateTime.UtcNow);
        await CreateCaseAsync(IdSeed(), set.Id);

        var found = await CreateController(user: 9).SetDetail(set.Id, CancellationToken.None);
        Assert.True(R.IsSuccess(found));
        Assert.Equal(set.Id, found.Data!.Set.Id);
        Assert.Single(found.Data.Cases);

        var missing = await CreateController(user: 9).SetDetail(set.Id + 1, CancellationToken.None);
        Assert.True(R.IsError(missing));

        var forbidden = await CreateController(user: 8).SetDetail(set.Id, CancellationToken.None);
        Assert.True(R.IsError(forbidden));

        var admin = await CreateController(admin: true).SetDetail(set.Id, CancellationToken.None);
        Assert.True(R.IsSuccess(admin));
    }

    [Fact]
    public async Task 由轨迹创建评测集应取当前用户为归属人()
    {
        var runId = IdSeed();
        await _events.AppendAsync(new AiExecutionEventWrite(runId, AiExecutionEventTypes.NodeFinished, "end",
            null, """{"nodeId":"end","content":"杭州明日晴","terminal":true}"""));

        var created = await CreateController(user: 9).CreateFromRuns(
            new AiEvalSetCreateRequest("天气回归", "线上轨迹", AgentId: 1, AgentVersionId: 2,
                SourceRunIds: [runId], Threshold: 0.6),
            CancellationToken.None);

        Assert.True(R.IsSuccess(created));
        Assert.Equal(9, created.Data!.Set.OwnerUserId);
        var single = Assert.Single(created.Data.Cases);
        Assert.Equal(runId, single.SourceRunId);
        using var input = System.Text.Json.JsonDocument.Parse(single.InputJson);
        Assert.Equal(runId, input.RootElement.GetProperty("sourceRunId").GetInt64());
        using var expectation = System.Text.Json.JsonDocument.Parse(single.ExpectationJson);
        Assert.Equal("杭州明日晴", expectation.RootElement.GetProperty("expected").GetString());
    }

    [Fact]
    public async Task 由单条运行创建评测集应对缺失未完成与无事件收敛稳定错误码()
    {
        var missing = await CreateController(user: 9).CreateFromRun(
            new AiEvalFromRunRequest(IdSeed(), "天气回归"), CancellationToken.None);
        Assert.True(R.IsError(missing));
        Assert.Equal("EVAL_RUN_NOT_FOUND", missing.ErrorCode);

        var runningRun = await _runStore.CreateAsync(new SysAiWorkflowRun
        {
            RunKey = $"run-running-{IdSeed()}",
            Source = SysAiWorkflowRun.SourceAutomation,
            AgentId = 1,
            AgentVersionId = 2,
            Status = AiWorkflowRunStatuses.Running
        });
        await _events.AppendAsync(new AiExecutionEventWrite(runningRun.Id, AiExecutionEventTypes.NodeFinished, "end",
            null, """{"nodeId":"end","content":"不该采用","terminal":true}"""));

        var running = await CreateController(user: 9).CreateFromRun(
            new AiEvalFromRunRequest(runningRun.Id, "天气回归"), CancellationToken.None);
        Assert.True(R.IsError(running));
        Assert.Equal("EVAL_RUN_NOT_COMPLETED", running.ErrorCode);

        var emptyRun = await _runStore.CreateAsync(new SysAiWorkflowRun
        {
            RunKey = $"run-empty-{IdSeed()}",
            Source = SysAiWorkflowRun.SourceChat,
            AgentId = 1,
            AgentVersionId = 2,
            Status = AiWorkflowRunStatuses.Succeeded
        });

        var empty = await CreateController(user: 9).CreateFromRun(
            new AiEvalFromRunRequest(emptyRun.Id, "天气回归"), CancellationToken.None);
        Assert.True(R.IsError(empty));
        Assert.Equal("EVAL_EVENTS_MISSING", empty.ErrorCode);
    }

    [Fact]
    public async Task 由单条运行创建评测集应固化人工期望并对同轨迹幂等()
    {
        var run = await _runStore.CreateAsync(new SysAiWorkflowRun
        {
            RunKey = $"run-success-{IdSeed()}",
            Source = SysAiWorkflowRun.SourceChat,
            AgentId = 3,
            AgentVersionId = 4,
            Status = AiWorkflowRunStatuses.Succeeded
        });
        await _events.AppendAsync(new AiExecutionEventWrite(run.Id, AiExecutionEventTypes.NodeFinished, "end",
            null, """{"nodeId":"end","content":"模型终答","terminal":true}"""));

        var controller = CreateController(user: 9);
        var first = await controller.CreateFromRun(
            new AiEvalFromRunRequest(run.Id, "轨迹回归", "人工期望"), CancellationToken.None);
        var second = await controller.CreateFromRun(
            new AiEvalFromRunRequest(run.Id, "轨迹回归", "人工期望"), CancellationToken.None);

        Assert.True(R.IsSuccess(first));
        Assert.True(R.IsSuccess(second));
        var single = Assert.Single(first.Data!.Cases);
        using var input = System.Text.Json.JsonDocument.Parse(single.InputJson);
        Assert.Equal(run.Id, input.RootElement.GetProperty("sourceRunId").GetInt64());
        using var expectation = System.Text.Json.JsonDocument.Parse(single.ExpectationJson);
        Assert.Equal("人工期望", expectation.RootElement.GetProperty("expected").GetString());
        Assert.Single(await _cases.ListBySetAsync(first.Data.Set.Id, CancellationToken.None));
    }

    [Fact]
    public async Task 批跑应执行并写回可解析的回归报告()
    {
        var set = await CreateSetAsync(IdSeed(), "批跑", ownerUserId: 9, DateTime.UtcNow);
        await CreateCaseAsync(IdSeed(), set.Id);

        var run = await CreateController(user: 9).BatchRun(set.Id,
            new AiEvalBatchRunRequest(
            [
                new AiEvalStrategyRequest("基线", "model-a"),
                new AiEvalStrategyRequest("对照", "model-b", ReplayMode: "live")
            ]),
            CancellationToken.None);

        Assert.True(R.IsSuccess(run));
        Assert.Equal(AiEvalRunStatuses.Succeeded, run.Data!.Status);
        Assert.Equal(2, run.Data.TotalCases);
        Assert.Equal(2, run.Data.PassedCases);
        Assert.NotNull(run.Data.Report);
        Assert.Equal(2, run.Data.Report!.Strategies.Count);
        Assert.All(run.Data.Report.Cases, item => Assert.True(item.Passed));
    }

    [Fact]
    public async Task 运行详情与时间线diff应只读回放生产事件()
    {
        var leftRunId = IdSeed();
        var rightRunId = IdSeed();
        await _events.AppendAsync(new AiExecutionEventWrite(leftRunId, AiExecutionEventTypes.NodeStarted, "a",
            null, """{"nodeId":"a"}"""));
        await _events.AppendAsync(new AiExecutionEventWrite(leftRunId, AiExecutionEventTypes.NodeFinished, "a",
            null, """{"nodeId":"a","content":"相同回答","nextNodeId":"b"}"""));
        await _events.AppendAsync(new AiExecutionEventWrite(rightRunId, AiExecutionEventTypes.NodeFinished, "a",
            null, """{"nodeId":"a","content":"漂移回答","nextNodeId":"c"}"""));

        var controller = CreateController(user: 9);
        var timeline = await controller.Timeline(leftRunId, afterSeq: null, CancellationToken.None);
        Assert.True(R.IsSuccess(timeline));
        Assert.Equal(2, timeline.Data!.Count);

        var incremental = await controller.Timeline(leftRunId, afterSeq: 1, CancellationToken.None);
        Assert.True(R.IsSuccess(incremental));
        var single = Assert.Single(incremental.Data!);
        Assert.Equal(AiExecutionEventTypes.NodeFinished, single.EventType);

        var diff = await controller.Diff(leftRunId, rightRunId, CancellationToken.None);
        Assert.True(R.IsSuccess(diff));
        var difference = Assert.Single(diff.Data!.Differences);
        Assert.True(difference.ContentChanged);
        Assert.True(difference.RouteChanged);
    }

    [Fact]
    public async Task 评测集运行记录应按归属可见且倒序返回()
    {
        var setId = IdSeed();
        await CreateSetAsync(setId, "运行记录集", 9, DateTime.UtcNow.AddMinutes(-10));
        await _runs.CreateAsync(new SysAiEvalRun
        {
            Id = IdSeed(),
            EvalSetId = setId,
            StrategyLabel = "baseline",
            Status = AiEvalRunStatuses.Succeeded,
            TotalCases = 2,
            PassedCases = 1,
            AvgScore = 0.5,
            CreateTime = DateTime.UtcNow.AddMinutes(-5),
        });
        await _runs.CreateAsync(new SysAiEvalRun
        {
            Id = IdSeed(),
            EvalSetId = setId,
            StrategyLabel = "candidate",
            Status = AiEvalRunStatuses.Failed,
            TotalCases = 2,
            PassedCases = 0,
            AvgScore = 0,
            ErrorCode = "MODEL_TIMEOUT",
            CreateTime = DateTime.UtcNow.AddMinutes(-1),
        });

        var owner = CreateController(user: 9);
        var runs = await owner.SetRuns(setId, limit: null, CancellationToken.None);
        Assert.True(R.IsSuccess(runs));
        Assert.Equal(2, runs.Data!.Count);
        Assert.Equal("candidate", runs.Data[0].StrategyLabel);

        var stranger = CreateController(user: 10);
        var denied = await stranger.SetRuns(setId, limit: null, CancellationToken.None);
        Assert.False(R.IsSuccess(denied));

        var admin = CreateController(admin: true);
        var all = await admin.SetRuns(setId, limit: 1, CancellationToken.None);
        Assert.True(R.IsSuccess(all));
        Assert.Single(all.Data!);
    }

    [Fact]
    public async Task 评测运行运维列表应按可见性过滤并支持状态筛选()
    {
        var mineSetId = IdSeed();
        var otherSetId = IdSeed();
        var mineRunId = IdSeed();
        var otherRunId = IdSeed();
        await CreateSetAsync(mineSetId, "我的集合", 9, DateTime.UtcNow.AddMinutes(-10));
        await CreateSetAsync(otherSetId, "他人集合", 8, DateTime.UtcNow.AddMinutes(-10));
        await _runs.CreateAsync(new SysAiEvalRun
        {
            Id = mineRunId,
            EvalSetId = mineSetId,
            StrategyLabel = "mine",
            Status = AiEvalRunStatuses.Failed,
            TotalCases = 2,
            PassedCases = 1,
            AvgScore = 0.5,
            CreateTime = DateTime.UtcNow.AddMinutes(-3),
        });
        await _runs.CreateAsync(new SysAiEvalRun
        {
            Id = otherRunId,
            EvalSetId = otherSetId,
            StrategyLabel = "other",
            Status = AiEvalRunStatuses.Succeeded,
            TotalCases = 2,
            PassedCases = 2,
            AvgScore = 1,
            CreateTime = DateTime.UtcNow.AddMinutes(-1),
        });

        var owner = await CreateController(user: 9).RunOpsPage(new AiEvalRunOpsFilter(), CancellationToken.None);
        Assert.True(R.IsSuccess(owner));
        var ownRow = Assert.Single(owner.Data!.Rows);
        Assert.Equal(mineRunId, ownRow.RunId);
        Assert.Equal("我的集合", ownRow.EvalSetName);

        var admin = await CreateController(admin: true).RunOpsPage(
            new AiEvalRunOpsFilter(Status: AiEvalRunStatuses.Succeeded), CancellationToken.None);
        Assert.True(R.IsSuccess(admin));
        Assert.Equal(1, admin.Data!.Total);
        var adminRow = Assert.Single(admin.Data.Rows);
        Assert.Equal(otherRunId, adminRow.RunId);
        Assert.Equal("他人集合", adminRow.EvalSetName);
    }

    [Fact]
    public async Task 批跑端点对非法ReplayMode应返回专属错误码且不创建运行()
    {
        var set = await CreateSetAsync(IdSeed(), "非法模式", ownerUserId: 9, DateTime.UtcNow);
        await CreateCaseAsync(IdSeed(), set.Id);

        var result = await CreateController(user: 9).BatchRun(set.Id,
            new AiEvalBatchRunRequest([new AiEvalStrategyRequest("坏策略", "model-a", ReplayMode: "freeze")]),
            CancellationToken.None);

        Assert.True(R.IsError(result));
        Assert.Equal("INVALID_REPLAY_MODE", result.ErrorCode);
        Assert.Null(result.Data);
        Assert.Empty(await _runs.ListBySetAsync(set.Id, limit: 10));
    }

    [Fact]
    public async Task 检查点列表与分叉端点应校验归属并后台推进新运行()
    {
        var provider = _provider!;
        var runStore = provider.GetRequiredService<IAiWorkflowRunStore>();
        var checkpointStore = provider.GetRequiredService<IAiWorkflowCheckpointStore>();
        var compiler = provider.GetRequiredService<AiWorkflowCompiler>();
        var dsl = ForkDsl();
        var compiled = compiler.BuildExecutable(dsl);

        var runId = IdSeed();
        var checkpointId = IdSeed() + 1;
        var runKey = $"orig-{runId}";
        await runStore.CreateAsync(new SysAiWorkflowRun
        {
            Id = runId,
            RunKey = runKey,
            Source = AiWorkflowRunSources.Chat,
            AgentId = 1,
            AgentVersionId = 2,
            OrchestrationMode = AiOrchestrationModes.Graph,
            WorkflowDslHash = compiled.SemanticHash,
            WorkflowSchemaVersion = AiWorkflowDsl.SupportedSchemaVersion,
            CompilerVersion = AiWorkflowDslCodec.CompilerVersion,
            Status = AiWorkflowRunStatuses.Running,
            BudgetNodes = 50,
            BudgetTokens = 10000,
            UsedNodes = 2,
            StartedAt = DateTime.UtcNow
        });
        var canvas = new AiCanvasState
        {
            RunId = runId,
            RunKey = runKey,
            Source = AiWorkflowRunSources.Chat,
            AgentId = 1,
            AgentVersionId = 2,
            UserId = 9,
            UserName = "owner",
            Query = "原始问题"
        };
        canvas.SetVariable("who", JsonElement.Parse("\"原值\""));
        canvas.MarkCompleted("b");
        canvas.SetOutput("v", new AiNodeOutput("secret-canvas-output"));
        canvas.MarkCompleted("v");
        await checkpointStore.AppendAsync(new SysAiWorkflowCheckpoint
        {
            Id = checkpointId,
            RunId = runId,
            NodeId = "v",
            Cursor = 2,
            StateJson = canvas.ToJson(),
            DslHash = compiled.SemanticHash,
            WorkflowSchemaVersion = AiWorkflowDsl.SupportedSchemaVersion,
            CompilerVersion = AiWorkflowDslCodec.CompilerVersion,
            Version = 1,
            CreateTime = DateTime.UtcNow
        });

        var holder = provider.GetRequiredService<ContextProviderHolder>();
        holder.Factory = binding => new AiOrchestrationPreparedRun(binding.AgentId, binding.AgentVersionId,
            binding.SessionId ?? "fork-session", dsl, "model-a", [], null, new AiAgentKnowledgeConfig(),
            CreateInertPorts(), binding.Query, binding.UserId, binding.UserName, binding.Source);

        var owner = CreateController(user: 9);
        var list = await owner.Checkpoints(runId, CancellationToken.None);
        Assert.True(R.IsSuccess(list));
        var item = Assert.Single(list.Data!);
        Assert.Equal(checkpointId, item.CheckpointId);
        Assert.Equal("completed", item.Status);
        Assert.DoesNotContain("secret-canvas-output", JsonSerializer.Serialize(list), StringComparison.Ordinal);

        var strangerList = await CreateController(user: 10).Checkpoints(runId, CancellationToken.None);
        Assert.True(R.IsError(strangerList));
        Assert.Equal(AiCheckpointForkException.Forbidden, strangerList.ErrorCode);

        var strangerFork = await CreateController(user: 10).Fork(
            new AiReplayForkRequest(runId, checkpointId), CancellationToken.None);
        Assert.True(R.IsError(strangerFork));
        Assert.Equal(AiCheckpointForkException.Forbidden, strangerFork.ErrorCode);

        var missingCheckpoint = await owner.Fork(
            new AiReplayForkRequest(runId, checkpointId + 999), CancellationToken.None);
        Assert.True(R.IsError(missingCheckpoint));
        Assert.Equal(AiCheckpointForkException.CheckpointNotFound, missingCheckpoint.ErrorCode);

        var forked = await owner.Fork(new AiReplayForkRequest(runId, checkpointId), CancellationToken.None);
        Assert.True(R.IsSuccess(forked));
        Assert.NotEqual(runId, forked.Data!.NewRunId);
        Assert.False(string.IsNullOrWhiteSpace(forked.Data.NewRunKey));

        var runStoreForPoll = runStore;
        var stopwatch = Stopwatch.StartNew();
        SysAiWorkflowRun? polled = null;
        while (stopwatch.Elapsed < TimeSpan.FromSeconds(15))
        {
            polled = await runStoreForPoll.GetAsync(forked.Data.NewRunId);
            if (polled is { Status: AiWorkflowRunStatuses.Succeeded or AiWorkflowRunStatuses.Failed })
            {
                break;
            }

            await Task.Delay(100);
        }

        Assert.NotNull(polled);
        Assert.True(polled.Status == AiWorkflowRunStatuses.Succeeded,
            $"分叉终态={polled.Status}, error={polled.ErrorCode}");
        Assert.Equal(checkpointId, polled.ForkedFromCheckpointId);
        Assert.Equal(runId, polled.ResumeFromRunId);
        Assert.Equal(AiWorkflowRunStatuses.Running, (await runStore.GetAsync(runId))!.Status);
        Assert.Single(await checkpointStore.ListByRunAsync(runId));
    }

    [Fact]
    public async Task 评测适配器非法ReplayMode与缺源运行应提前失败不触达运行时()
    {
        var harness = new AdapterHarness();
        var adapter = harness.CreateAdapter();

        var invalid = await adapter.ExecuteAsync(1, 2,
            new AiEvalCaseInput("问", JsonElement.Parse("{}")),
            new AiEvalStrategy("s", "model-live", "freeze"));
        Assert.Equal("Failed", invalid.Status);
        Assert.Equal("INVALID_REPLAY_MODE", invalid.ErrorCode);

        var missingSource = await adapter.ExecuteAsync(1, 2,
            new AiEvalCaseInput("问", JsonElement.Parse("{}")),
            new AiEvalStrategy("s", "model-live", AiEvalReplayModes.Recorded));
        Assert.Equal("Failed", missingSource.Status);
        Assert.Equal("REPLAY_RECORD_MISSING", missingSource.ErrorCode);

        await harness.AgentReader.DidNotReceive().GetPublishedVersionAsync(
            Arg.Any<long>(), Arg.Any<CancellationToken>());
        await harness.Runner.DidNotReceiveWithAnyArgs().TryDispatchAsync(default!, default, default);
    }

    [Fact]
    public async Task 评测适配器recorded模式应消费模型智能体与工具录制且零真实调用并透传引用绑定()
    {
        var harness = new AdapterHarness();
        const long sourceRunId = 7788;
        var rows = new[]
        {
            Row(1, sourceRunId, AiExecutionEventTypes.ModelCall, "m",
                """{"replay":{"source":"model","modelKey":"model-old","responseContent":"模型录制1","truncated":false}}"""),
            Row(2, sourceRunId, AiExecutionEventTypes.ModelCall, "m",
                """{"replay":{"source":"model","modelKey":"model-old","responseContent":"模型录制2","truncated":false}}"""),
            Row(3, sourceRunId, AiExecutionEventTypes.ModelCall, "ag",
                """{"replay":{"source":"agent","responseContent":"智能体录制","truncated":false}}"""),
            Row(4, sourceRunId, AiExecutionEventTypes.ToolResult, "t",
                """{"replay":{"toolName":"weather","content":"工具录制","truncated":false}}"""),
            Row(5, sourceRunId, AiExecutionEventTypes.NodeFinished, "end",
                """{"nodeId":"end","content":"模型录制1|模型录制2|智能体录制|工具录制","terminal":true}""")
        };
        harness.Events.ListByRunAsync(sourceRunId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiExecutionEventRow>>(rows));
        harness.Runner.TryDispatchAsync(Arg.Any<AiChatRequest>(), Arg.Any<AiOrchestrationPreparedRun>(),
                Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                var prepared = call.Arg<AiOrchestrationPreparedRun>()!;
                Assert.Same(harness.Binder, prepared.Ports.CitationBinder);
                var first = await prepared.Ports.Model.InvokeAsync(ModelReq("m", "m0"));
                var second = await prepared.Ports.Model.InvokeAsync(ModelReq("m", "m1"));
                var agent = await prepared.Ports.Agent.RunAsync(new AiNodeAgentRequest(
                    CallCtx("ag", AiNodeTypes.Agent), "orig", "sys", [], [], null, 1, false));
                var tool = await prepared.Ports.Tool.InvokeAsync(new AiToolInvokeRequest(
                    CallCtx("t", AiNodeTypes.Tool), "weather", "{}"));
                var combined = $"{first.Content}|{second.Content}|{agent.Content}|{tool.Content}";
                return (AiChatReply?)new AiChatReply("s", combined, "model-live", InputTokens: 4, OutputTokens: 6);
            });
        var adapter = harness.CreateAdapter();

        var result = await adapter.ExecuteAsync(1, 2,
            new AiEvalCaseInput("问", JsonElement.Parse("{}"), sourceRunId),
            new AiEvalStrategy("录制", "model-live", AiEvalReplayModes.Recorded));

        Assert.Equal("Succeeded", result.Status);
        Assert.Equal("模型录制1|模型录制2|智能体录制|工具录制", result.Content);
        Assert.Equal(4, result.InputTokens);
        await harness.Model.DidNotReceiveWithAnyArgs().InvokeAsync(default!, default);
        await harness.Agent.DidNotReceiveWithAnyArgs().RunAsync(default!, default);
        await harness.Tool.DidNotReceiveWithAnyArgs().InvokeAsync(default!, default);
    }

    [Fact]
    public async Task 评测适配器recorded截断或缺记录或工具名漂移应收敛REPLAY_RECORD_MISSING而不回落live()
    {
        var harness = new AdapterHarness();
        const long sourceRunId = 8899;
        harness.Events.ListByRunAsync(sourceRunId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiExecutionEventRow>>([
                Row(1, sourceRunId, AiExecutionEventTypes.ModelCall, "m",
                    """{"replay":{"source":"model","responseContent":"截断正文","truncated":true}}""")
            ]));
        harness.Runner.TryDispatchAsync(Arg.Any<AiChatRequest>(), Arg.Any<AiOrchestrationPreparedRun>(),
                Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                var ports = call.Arg<AiOrchestrationPreparedRun>()!.Ports;
                var consumed = await ports.Model.InvokeAsync(ModelReq("m", "m0"));
                return (AiChatReply?)new AiChatReply("s", consumed.Content, "m");
            });
        var adapter = harness.CreateAdapter();

        var result = await adapter.ExecuteAsync(1, 2,
            new AiEvalCaseInput("问", JsonElement.Parse("{}"), sourceRunId),
            new AiEvalStrategy("录制", "model-live", AiEvalReplayModes.Recorded));

        Assert.Equal("Failed", result.Status);
        Assert.Equal("REPLAY_RECORD_MISSING", result.ErrorCode);
        Assert.Null(result.Content);
        await harness.Model.DidNotReceiveWithAnyArgs().InvokeAsync(default!, default);

        var emptyHarness = new AdapterHarness();
        emptyHarness.Events.ListByRunAsync(sourceRunId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiExecutionEventRow>>([]));
        emptyHarness.Runner.TryDispatchAsync(Arg.Any<AiChatRequest>(), Arg.Any<AiOrchestrationPreparedRun>(),
                Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                var consumed = await call.Arg<AiOrchestrationPreparedRun>()!.Ports.Model
                    .InvokeAsync(ModelReq("m", "m0"));
                return (AiChatReply?)new AiChatReply("s", consumed.Content, "m");
            });
        var missingResult = await emptyHarness.CreateAdapter().ExecuteAsync(1, 2,
            new AiEvalCaseInput("问", JsonElement.Parse("{}"), sourceRunId),
            new AiEvalStrategy("录制", "model-live", AiEvalReplayModes.Recorded));
        Assert.Equal("REPLAY_RECORD_MISSING", missingResult.ErrorCode);
        await emptyHarness.Model.DidNotReceiveWithAnyArgs().InvokeAsync(default!, default);
    }

    [Fact]
    public async Task 评测适配器recorded终答与源运行不一致应失败并保留diff()
    {
        var harness = new AdapterHarness();
        const long sourceRunId = 9900;
        harness.Events.ListByRunAsync(sourceRunId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<AiExecutionEventRow>>([
                Row(1, sourceRunId, AiExecutionEventTypes.ModelCall, "m",
                    """{"replay":{"source":"model","responseContent":"录制正文","truncated":false}}"""),
                Row(2, sourceRunId, AiExecutionEventTypes.NodeFinished, "end",
                    """{"nodeId":"end","content":"源运行终答","terminal":true}""")
            ]));
        harness.Runner.TryDispatchAsync(Arg.Any<AiChatRequest>(), Arg.Any<AiOrchestrationPreparedRun>(),
                Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                var consumed = await call.Arg<AiOrchestrationPreparedRun>()!.Ports.Model
                    .InvokeAsync(ModelReq("m", "m0"));
                return (AiChatReply?)new AiChatReply("s", $"漂移终答:{consumed.Content}", "m");
            });

        var result = await harness.CreateAdapter().ExecuteAsync(1, 2,
            new AiEvalCaseInput("问", JsonElement.Parse("{}"), sourceRunId),
            new AiEvalStrategy("录制", "model-live", AiEvalReplayModes.Recorded));

        Assert.Equal("Failed", result.Status);
        Assert.Equal("REPLAY_OUTPUT_MISMATCH", result.ErrorCode);
        Assert.Equal("漂移终答:录制正文", result.Content);
    }

    [Fact]
    public async Task 评测适配器live模式应替换模型键并透传真实模型端口()
    {
        var harness = new AdapterHarness();
        harness.Model.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(new AiNodeModelResult("真实模型输出", null, 2, 3,
                call.Arg<AiNodeModelRequest>().ModelKey, null, false)));
        harness.Runner.TryDispatchAsync(Arg.Any<AiChatRequest>(), Arg.Any<AiOrchestrationPreparedRun>(),
                Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                var ports = call.Arg<AiOrchestrationPreparedRun>()!.Ports;
                Assert.Same(harness.Binder, ports.CitationBinder);
                var output = await ports.Model.InvokeAsync(ModelReq("m", "原模型键"));
                return (AiChatReply?)new AiChatReply("s", output.Content, output.ModelKey ?? "", InputTokens: 2, OutputTokens: 3);
            });

        var result = await harness.CreateAdapter().ExecuteAsync(1, 2,
            new AiEvalCaseInput("问", JsonElement.Parse("{}")),
            new AiEvalStrategy("在线", "model-live", AiEvalReplayModes.Live));

        Assert.Equal("Succeeded", result.Status);
        Assert.Equal("真实模型输出", result.Content);
        await harness.Model.Received(1).InvokeAsync(
            Arg.Is<AiNodeModelRequest>(request => request.ModelKey == "model-live"), Arg.Any<CancellationToken>());
    }

    private AiEvalController CreateController(long user = 0, bool admin = false)
    {
        var loginUser = new LoginUser { UserId = user };
        if (admin)
        {
            loginUser.UserId = SystemConstants.SuperAdminUserId;
        }

        var provider = _provider ?? throw new InvalidOperationException("宿主未初始化");
        var currentUser = new FakeCurrentUser(loginUser);
        var forkService = new AiCheckpointForkService(
            provider.GetRequiredService<IAiWorkflowRunStore>(),
            provider.GetRequiredService<IAiWorkflowCheckpointStore>(),
            _events,
            provider.GetRequiredService<AiWorkflowCompiler>(),
            provider.GetRequiredService<AiWorkflowRunner>(),
            currentUser,
            provider.GetRequiredService<IAiOrchestrationRunContextProvider>(),
            Microsoft.Extensions.Options.Options.Create(new AiOrchestrationOptions()),
            Microsoft.Extensions.Options.Options.Create(new AiReplayOptions()),
            provider.GetRequiredService<ILogger<AiCheckpointForkService>>(),
            provider.GetRequiredService<AiWorkflowRunLifecycle>());
        return new AiEvalController(
            _sets,
            _cases,
            provider.GetRequiredService<IAiEvalRunStore>(),
            provider.GetRequiredService<IAiEvalRunOpsQueries>(),
            provider.GetRequiredService<AiEvalService>(),
            provider.GetRequiredService<AiReplayService>(),
            _events,
            provider.GetRequiredService<IAiWorkflowRunStore>(),
            provider.GetRequiredService<AiEvalFromRunService>(),
            currentUser,
            forkService,
            provider.GetRequiredService<IServiceScopeFactory>());
    }

    private async Task<SysAiEvalSet> CreateSetAsync(long id, string name, long? ownerUserId, DateTime createTime)
    {
        return await _sets.CreateAsync(new SysAiEvalSet
        {
            Id = id,
            Name = name,
            OwnerUserId = ownerUserId,
            AgentId = 1,
            AgentVersionId = 2,
            CreateTime = createTime,
        });
    }

    private async Task<SysAiEvalCase> CreateCaseAsync(long id, long setId)
    {
        return await _cases.CreateAsync(new SysAiEvalCase
        {
            Id = id,
            SetId = setId,
            Title = $"用例 {id}",
            InputJson = """{"query":"在吗","variables":{},"sourceRunId":null}""",
            ExpectationJson = """{"expected":"回答"}""",
            Threshold = SysAiEvalCase.DefaultThreshold,
        });
    }

    private static long IdSeed()
    {
        var tick = DateTime.UtcNow.Ticks;
        var counter = Interlocked.Increment(ref _idCounter);
        return Math.Abs(tick % 1_000_000_000 + counter * 7919) + 10_000;
    }

    private static int _idCounter;

    private static AiExecutionEventRow Row(long seq, long runId, string eventType, string nodeId, string payload)
        => new(seq, seq, null, eventType, nodeId, payload, new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc));

    private static AiNodeCallContext CallCtx(string nodeId, string nodeType)
        => new(1, "rk", 1, 2, null, nodeId, nodeType, AiWorkflowRunSources.Automation);

    private static AiNodeModelRequest ModelReq(string nodeId, string modelKey)
        => new(CallCtx(nodeId, AiNodeTypes.Llm), modelKey, "sys",
            [new AiNodeChatMessage("user", "hi")], null, null, 256);

    private static AiWorkflowDsl ForkDsl() => new(AiWorkflowDsl.SupportedSchemaVersion,
        [
            new AiWorkflowNode("b", AiNodeTypes.Begin, "b"),
            new AiWorkflowNode("v", AiNodeTypes.Variable, "v",
                JsonElement.Parse("{\"assignments\":[{\"name\":\"who\",\"valueTemplate\":\"已更新\",\"type\":\"string\"}]}")),
            new AiWorkflowNode("end", AiNodeTypes.Message, "end",
                JsonElement.Parse("{\"template\":\"{{who}}\",\"terminal\":true}"))
        ],
        [
            new AiWorkflowEdge("b", "v", AiEdgeKinds.Sequential),
            new AiWorkflowEdge("v", "end", AiEdgeKinds.Sequential)
        ],
        new Dictionary<string, AiWorkflowVariable> { ["who"] = new("string", JsonElement.Parse("\"默认\"")) });

    private static AiNodePorts CreateInertPorts()
    {
        var mask = Substitute.For<IAiNodeContentMaskPort>();
        mask.MaskAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.Arg<string>()));
        return new AiNodePorts(Substitute.For<IAiNodeModelInvoker>(), Substitute.For<IAiNodeAgentRunner>(),
            Substitute.For<IAiToolInvoker>(), null, Substitute.For<IAiNodeQuotaPort>(), mask);
    }

    private sealed class ContextProviderHolder
    {
        public Func<AiOrchestrationRunBinding, AiOrchestrationPreparedRun>? Factory { get; set; }
    }

    private sealed class StubContextProvider(ContextProviderHolder holder) : IAiOrchestrationRunContextProvider
    {
        public Task<AiOrchestrationPreparedRun?> PrepareAsync(AiChatRequest request, CancellationToken ct = default)
            => Task.FromResult<AiOrchestrationPreparedRun?>(null);

        public Task<AiOrchestrationPreparedRun> PrepareResumeAsync(AiOrchestrationRunBinding binding,
            CancellationToken ct = default)
            => Task.FromResult(holder.Factory!(binding));
    }

    private sealed class AdapterHarness
    {
        public IAiAgentRuntimeReader AgentReader { get; } = Substitute.For<IAiAgentRuntimeReader>();
        public IAiModelRegistry ModelRegistry { get; } = Substitute.For<IAiModelRegistry>();
        public IAiNodeModelInvoker Model { get; } = Substitute.For<IAiNodeModelInvoker>();
        public IAiNodeAgentRunner Agent { get; } = Substitute.For<IAiNodeAgentRunner>();
        public IAiToolInvoker Tool { get; } = Substitute.For<IAiToolInvoker>();
        public IAiNodeQuotaPort Quota { get; } = Substitute.For<IAiNodeQuotaPort>();
        public IAiNodeContentMaskPort Mask { get; } = Substitute.For<IAiNodeContentMaskPort>();
        public IExecutionEventStore Events { get; } = Substitute.For<IExecutionEventStore>();
        public IAiOrchestrationRunner Runner { get; } = Substitute.For<IAiOrchestrationRunner>();
        public IAiCitationBinder Binder { get; } = Substitute.For<IAiCitationBinder>();

        public AdapterHarness()
        {
            var snapshot = new AiAgentSnapshot("single", "base-model",
                new AiAgentPromptSnapshot("p", 1, "sys"), new AiAgentModelParameters(),
                new AiAgentKnowledgeConfig(), new AiAgentSkillsConfig(), new AiAgentOrchestrationConfig(),
                new AiAgentBasicConfig(), OrchestrationMode: AiOrchestrationModes.Graph, Workflow: ForkDsl());
            AgentReader.GetPublishedVersionAsync(2, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<AiPublishedAgent?>(new AiPublishedAgent(1, 2, "agent", "名称", null,
                    1, "hash", snapshot, [])));
            ModelRegistry.ResolveAsync(Arg.Any<string?>(), Arg.Any<CancellationToken>())
                .Returns(call => Task.FromResult(new AiModelDescriptor(1, call.Arg<string?>() ?? "model-live",
                    "模型", null, "http://localhost:1", "m", null, 30, 10, null, true, true)));
            Mask.MaskAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(call => Task.FromResult(call.Arg<string>()));
        }

        public AiEvalExecutionAdapter CreateAdapter()
            => new(AgentReader, ModelRegistry, Model, Agent, Tool, [], Quota, Mask, Events, Runner,
                new FakeCurrentUser(new LoginUser { UserId = 9 }),
                NullLogger<AiEvalExecutionAdapter>.Instance, Binder);
    }

    private sealed class FakeCurrentUser(LoginUser? user) : ICurrentUser
    {
        public LoginUser? LoginUser => user;

        public bool IsLoggedIn => user is not null;

        public long? UserId => user?.UserId;

        public long? DeptId => user?.DeptId;

        public string? ClientId => user?.ClientId;

        public bool IsAdmin => user?.IsSuperAdmin ?? false;
    }

    private sealed class FakeEvalExecutor : IAiEvalExecutionPort
    {
        public Task<AiEvalExecutionResult> ExecuteAsync(long agentId, long agentVersionId,
            AiEvalCaseInput input, AiEvalStrategy strategy, CancellationToken ct = default)
            => Task.FromResult(new AiEvalExecutionResult("Succeeded", "回答内容", null, 3, 4));
    }

    private sealed class FakeJudgeInvoker : IAiNodeModelInvoker
    {
        public Task<AiNodeModelResult> InvokeAsync(AiNodeModelRequest request, CancellationToken ct = default)
            => Task.FromResult(new AiNodeModelResult("""{"score":0.9,"reason":"达标"}""", null, 1, 2,
                request.ModelKey, null, false));

        public IAsyncEnumerable<AiNodeStreamFrame> OpenStreamAsync(AiNodeModelRequest request,
            CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
