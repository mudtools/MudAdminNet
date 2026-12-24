using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.SharedKernel.Serialization;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace MudAdmin.Modules.AiOrchestration.Tests.Runtime;

/// <summary>
/// 回归评测服务用例（FR-F.4，S4-3）：生产轨迹转用例、多策略批跑聚合、阈值判定、
/// 评判/执行失败的 0 分收敛、总闸拒绝与并发上限。
/// </summary>
public class AiEvalServiceTests
{
    [Fact]
    public async Task 轨迹转用例应提取查询变量与终端期望()
    {
        var events = new FakeEventStore();
        events.Seed(7,
            Row(1, AiExecutionEventTypes.NodeFinished, "b", """{"nodeId":"b","content":""}"""),
            Row(2, AiExecutionEventTypes.NodeFinished, "m",
                """{"nodeId":"m","content":"杭州明日晴","terminal":true}"""));
        // 无 terminal 标记的轨迹：期望回退为最后完成的节点输出
        events.Seed(8,
            Row(1, AiExecutionEventTypes.NodeFinished, "a", """{"nodeId":"a","content":"第一回答"}"""),
            Row(2, AiExecutionEventTypes.NodeFinished, "b", """{"nodeId":"b","content":"第二回答"}"""));

        var checkpoints = new FakeCheckpointStore();
        checkpoints.Seed(7, new SysAiWorkflowCheckpoint
        {
            Id = 1,
            RunId = 7,
            NodeId = "b",
            Cursor = 1,
            StateJson = Canvas("杭州明天天气", ("city", "\"杭州\""), ("days", "3")),
        });

        var sets = new FakeEvalSetStore();
        var cases = new FakeEvalCaseStore();
        var service = CreateService(sets, cases, new FakeEvalRunStore(), events, checkpoints,
            Substitute.For<IAiEvalExecutionPort>(), Substitute.For<IAiNodeModelInvoker>());

        var set = await service.CreateSetFromRunAsync(new AiEvalSetDraft("天气回归", " 线上轨迹 ",
            AgentId: 1, AgentVersionId: 2, OwnerUserId: 99, SourceRunIds: [7, 8], Threshold: 0.6));

        Assert.Equal("天气回归", set.Name);
        Assert.Equal("线上轨迹", set.Description);
        Assert.Equal(2, set.CasesCount);

        var created = Assert.Single(cases.All, item => item.SourceRunId == 7);
        Assert.Equal("杭州明天天气", created.Title);
        Assert.Equal(0.6, created.Threshold);

        using var input = JsonDocument.Parse(created.InputJson);
        Assert.Equal("杭州明天天气", input.RootElement.GetProperty("query").GetString());
        var variables = input.RootElement.GetProperty("variables");
        Assert.Equal("杭州", variables.GetProperty("city").GetString());
        Assert.Equal(3, variables.GetProperty("days").GetInt32());
        Assert.DoesNotContain(variables.EnumerateObject(),
            pair => pair.Name.StartsWith("variables:", StringComparison.Ordinal));

        using var expectation = JsonDocument.Parse(created.ExpectationJson);
        Assert.Equal("杭州明日晴", expectation.RootElement.GetProperty("expected").GetString());

        var fallback = Assert.Single(cases.All, item => item.SourceRunId == 8);
        Assert.Equal("轨迹 8", fallback.Title);
        using var fallbackExpectation = JsonDocument.Parse(fallback.ExpectationJson);
        Assert.Equal("第二回答", fallbackExpectation.RootElement.GetProperty("expected").GetString());
    }

    [Fact]
    public async Task 多策略批跑应按策略聚合并写回成功报告()
    {
        var (service, runs, _) = await SeedBatchAsync(
            cases: [Case(11, threshold: 0.6)],
            strategies:
            [
                new AiEvalStrategy("基线", "model-a"),
                new AiEvalStrategy("对照", "model-b"),
            ],
            judgeScores: new Dictionary<string, double> { ["model-a"] = 0.9, ["model-b"] = 0.3 });

        var run = Assert.Single(runs.All);
        Assert.Equal(AiEvalRunStatuses.Succeeded, run.Status);
        Assert.Equal(2, run.TotalCases);
        Assert.Equal(1, run.PassedCases);
        Assert.Equal(0.6, run.AvgScore, precision: 6);
        Assert.NotNull(run.StartedAt);
        Assert.NotNull(run.FinishedAt);
        Assert.Contains("model-a", run.StrategyJson);
        Assert.Contains("model-b", run.StrategyJson);

        var report = JsonSerializer.Deserialize<AiEvalReport>(run.ReportJson!, JsonDefaults.Storage)!;
        Assert.Equal(2, report.Cases.Count);
        Assert.Equal(2, report.Strategies.Count);
        var baseline = Assert.Single(report.Strategies, item => item.Label == "基线");
        Assert.Equal("model-a", baseline.ModelKey);
        Assert.Equal(1, baseline.Total);
        Assert.Equal(1, baseline.Passed);
        Assert.Equal(0.9, baseline.AvgScore, precision: 6);
        var control = Assert.Single(report.Strategies, item => item.Label == "对照");
        Assert.Equal(0, control.Passed);
    }

    [Fact]
    public async Task 分数低于阈值应判未达标()
    {
        var (service, runs, _) = await SeedBatchAsync(
            cases: [Case(11, threshold: 0.95)],
            strategies: [new AiEvalStrategy("基线", "model-a")],
            judgeScores: new Dictionary<string, double> { ["model-a"] = 0.8 });

        var run = Assert.Single(runs.All);
        Assert.Equal(AiEvalRunStatuses.Succeeded, run.Status);
        Assert.Equal(1, run.TotalCases);
        Assert.Equal(0, run.PassedCases);
        Assert.Equal(0.8, run.AvgScore, precision: 6);
    }

    [Fact]
    public async Task 评判非法输出应按零分收敛且整批仍成功()
    {
        var (service, runs, judge) = await SeedBatchAsync(
            cases: [Case(11, threshold: 0.6)],
            strategies: [new AiEvalStrategy("基线", "model-a")],
            judgeContent: "我没法给出分数");

        var run = Assert.Single(runs.All);
        Assert.Equal(AiEvalRunStatuses.Succeeded, run.Status);
        Assert.Equal(0, run.PassedCases);
        Assert.Equal(0, run.AvgScore);
        var report = JsonSerializer.Deserialize<AiEvalReport>(run.ReportJson!, JsonDefaults.Storage)!;
        var score = Assert.Single(report.Cases);
        Assert.Contains("无法解析为分数", score.Reason);

        await judge.Received(1).InvokeAsync(Arg.Is<AiNodeModelRequest>(request =>
            request.Messages.Count == 1 && request.Messages[0].Role == "user"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 执行抛错应按零分记录理由且整批仍成功()
    {
        var executor = Substitute.For<IAiEvalExecutionPort>();
        executor.ExecuteAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<AiEvalCaseInput>(),
                Arg.Any<AiEvalStrategy>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("端口未装配"));

        var (service, runs, _) = await SeedBatchAsync(
            cases: [Case(11, threshold: 0.6)],
            strategies: [new AiEvalStrategy("基线", "model-a")],
            executor: executor);

        var run = Assert.Single(runs.All);
        Assert.Equal(AiEvalRunStatuses.Succeeded, run.Status);
        Assert.Equal(0, run.PassedCases);
        var report = JsonSerializer.Deserialize<AiEvalReport>(run.ReportJson!, JsonDefaults.Storage)!;
        var score = Assert.Single(report.Cases);
        Assert.Equal("Failed", score.Status);
        Assert.StartsWith("执行失败：", score.Reason);
    }

    [Fact]
    public async Task 无终态输出应按零分记录状态与错误码()
    {
        var (service, runs, _) = await SeedBatchAsync(
            cases: [Case(11, threshold: 0.6)],
            strategies: [new AiEvalStrategy("基线", "model-a")],
            execution: new AiEvalExecutionResult("Failed", null, "TIMEOUT", 0, 0));

        var run = Assert.Single(runs.All);
        Assert.Equal(AiEvalRunStatuses.Succeeded, run.Status);
        var report = JsonSerializer.Deserialize<AiEvalReport>(run.ReportJson!, JsonDefaults.Storage)!;
        var score = Assert.Single(report.Cases);
        Assert.Equal(0, score.Score);
        Assert.Contains("无终态输出", score.Reason);
        Assert.Contains("TIMEOUT", score.Reason);
        Assert.Equal("Failed", score.Status);
    }

    [Fact]
    public async Task 总闸关闭应拒绝发起且不落运行()
    {
        var sets = new FakeEvalSetStore();
        var runs = new FakeEvalRunStore();
        sets.Seed(new SysAiEvalSet { Id = 5, Name = "集", AgentId = 1, AgentVersionId = 2 });
        var cases = new FakeEvalCaseStore();
        cases.Seed(Case(11, setId: 5));

        var service = CreateService(sets, cases, runs, new FakeEventStore(), new FakeCheckpointStore(),
            Substitute.For<IAiEvalExecutionPort>(), Substitute.For<IAiNodeModelInvoker>(),
            enabled: false);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.BatchRunAsync(5,
            [new AiEvalStrategy("基线", "model-a")]));
        Assert.Empty(runs.All);
    }

    [Fact]
    public async Task 批跑并发不得超过配置上限()
    {
        const int maxParallel = 2;
        var gate = new object();
        var current = 0;
        var observed = 0;

        var executor = Substitute.For<IAiEvalExecutionPort>();
        executor.ExecuteAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<AiEvalCaseInput>(),
                Arg.Any<AiEvalStrategy>(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                var now = Interlocked.Increment(ref current);
                lock (gate)
                {
                    observed = Math.Max(observed, now);
                }

                await Task.Delay(30);
                Interlocked.Decrement(ref current);
                return new AiEvalExecutionResult("Succeeded", "回答", null, 1, 1);
            });

        var (service, runs, _) = await SeedBatchAsync(
            cases:
            [
                Case(11), Case(12), Case(13), Case(14), Case(15),
            ],
            strategies: [new AiEvalStrategy("基线", "model-a")],
            executor: executor,
            maxParallel: maxParallel);

        var run = Assert.Single(runs.All);
        Assert.Equal(AiEvalRunStatuses.Succeeded, run.Status);
        Assert.Equal(5, run.TotalCases);
        Assert.True(observed > 0, "批跑应有实际并发执行");
        Assert.True(observed <= maxParallel, $"并发数 {observed} 超过上限 {maxParallel}");
    }

    private static async Task<(AiEvalService Service, FakeEvalRunStore Runs, IAiNodeModelInvoker Judge)> SeedBatchAsync(
        IReadOnlyList<SysAiEvalCase> cases,
        IReadOnlyList<AiEvalStrategy> strategies,
        Dictionary<string, double>? judgeScores = null,
        string? judgeContent = null,
        IAiEvalExecutionPort? executor = null,
        AiEvalExecutionResult? execution = null,
        int maxParallel = 2)
    {
        var setStore = new FakeEvalSetStore();
        var set = setStore.Seed(new SysAiEvalSet { Name = "集", AgentId = 1, AgentVersionId = 2 });
        var caseStore = new FakeEvalCaseStore();
        foreach (var evalCase in cases)
        {
            evalCase.SetId = set.Id;
            caseStore.Seed(evalCase);
        }

        var runs = new FakeEvalRunStore();
        var executorPort = executor ?? Substitute.For<IAiEvalExecutionPort>();
        if (execution is not null || executor is null)
        {
            executorPort.ExecuteAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<AiEvalCaseInput>(),
                    Arg.Any<AiEvalStrategy>(), Arg.Any<CancellationToken>())
                .Returns(execution ?? new AiEvalExecutionResult("Succeeded", "回答", null, 7, 3));
        }

        var judge = Substitute.For<IAiNodeModelInvoker>();
        judge.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var modelKey = call.Arg<AiNodeModelRequest>().ModelKey;
                var content = judgeContent
                    ?? $"{{\"score\":{FormatScore(judgeScores?.TryGetValue(modelKey, out var score) == true ? score : 0.8)},\"reason\":\"ok\"}}";
                return new AiNodeModelResult(content, null, 1, 1, modelKey, null, BudgetExceeded: false);
            });

        var service = CreateService(setStore, caseStore, runs, new FakeEventStore(), new FakeCheckpointStore(),
            executorPort, judge, enabled: true, maxParallel: maxParallel);

        await service.BatchRunAsync(set.Id, strategies);
        return (service, runs, judge);
    }

    private static string FormatScore(double score) => score.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture);

    private static SysAiEvalCase Case(long id, long setId = 0, double threshold = 0.6) => new()
    {
        Id = id,
        SetId = setId,
        Title = $"用例 {id}",
        InputJson = """{"query":"在吗","variables":{}}""",
        ExpectationJson = """{"expected":"在"}""",
        Threshold = threshold,
    };

    private static AiEvalService CreateService(
        IAiEvalSetStore sets,
        IAiEvalCaseStore cases,
        IAiEvalRunStore runs,
        IExecutionEventStore events,
        IAiWorkflowCheckpointStore checkpoints,
        IAiEvalExecutionPort executor,
        IAiNodeModelInvoker judge,
        bool enabled = true,
        int maxParallel = 2)
        => new(sets, cases, runs, events, checkpoints, executor, judge,
            Options.Create(new AiReplayOptions { Enabled = enabled, MaxEvalParallel = maxParallel }),
            TimeProvider.System, NullLogger<AiEvalService>.Instance);

    private static string Canvas(string query, params (string Key, string RawJson)[] variables)
    {
        var canvas = new AiCanvasState { Query = query, AgentId = 1, AgentVersionId = 2 };
        foreach (var (key, rawJson) in variables)
        {
            canvas.SetVariable(key, JsonElementParse(rawJson));
        }

        return canvas.ToJson();
    }

    private static AiExecutionEventRow Row(long seq, string eventType, string nodeId, string payloadJson)
        => new(0, seq, null, eventType, nodeId, payloadJson, DateTime.UnixEpoch);

    private static JsonElement JsonElementParse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private sealed class FakeEvalSetStore : IAiEvalSetStore
    {
        private readonly Dictionary<long, SysAiEvalSet> _rows = new();

        public SysAiEvalSet Seed(SysAiEvalSet evalSet)
        {
            if (evalSet.Id == 0)
            {
                evalSet.Id = _rows.Count + 1;
            }

            _rows[evalSet.Id] = evalSet;
            return evalSet;
        }

        public Task<SysAiEvalSet?> GetAsync(long setId, CancellationToken ct = default)
            => Task.FromResult(_rows.TryGetValue(setId, out var row) ? row : null);

        public Task<SysAiEvalSet> CreateAsync(SysAiEvalSet evalSet, CancellationToken ct = default)
            => Task.FromResult(Seed(evalSet));

        public Task<IReadOnlyList<SysAiEvalSet>> ListByOwnerAsync(long? ownerUserId, int limit,
            CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<bool> SetCasesCountAsync(long setId, int count, DateTime nowUtc, CancellationToken ct = default)
        {
            if (_rows.TryGetValue(setId, out var row))
            {
                row.CasesCount = count;
                return Task.FromResult(true);
            }

            return Task.FromResult(false);
        }
    }

    private sealed class FakeEvalCaseStore : IAiEvalCaseStore
    {
        private readonly List<SysAiEvalCase> _rows = [];

        public IReadOnlyList<SysAiEvalCase> All => _rows;

        public void Seed(SysAiEvalCase evalCase)
        {
            if (evalCase.Id == 0)
            {
                evalCase.Id = _rows.Count + 1;
            }

            _rows.Add(evalCase);
        }

        public Task<SysAiEvalCase?> GetAsync(long caseId, CancellationToken ct = default)
            => Task.FromResult(_rows.FirstOrDefault(item => item.Id == caseId));

        public Task<SysAiEvalCase> CreateAsync(SysAiEvalCase evalCase, CancellationToken ct = default)
        {
            Seed(evalCase);
            return Task.FromResult(evalCase);
        }

        public Task<IReadOnlyList<SysAiEvalCase>> ListBySetAsync(long setId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<SysAiEvalCase>>(
                _rows.Where(item => item.SetId == setId).OrderBy(static item => item.Id).ToList());
    }

    private sealed class FakeEvalRunStore : IAiEvalRunStore
    {
        private readonly Dictionary<long, SysAiEvalRun> _rows = new();

        public IReadOnlyList<SysAiEvalRun> All => _rows.Values.ToList();

        public Task<SysAiEvalRun?> GetAsync(long runId, CancellationToken ct = default)
            => Task.FromResult(_rows.TryGetValue(runId, out var row) ? row : null);

        public Task<SysAiEvalRun> CreateAsync(SysAiEvalRun evalRun, CancellationToken ct = default)
        {
            if (evalRun.Id == 0)
            {
                evalRun.Id = _rows.Count + 500;
            }

            _rows[evalRun.Id] = evalRun;
            return Task.FromResult(evalRun);
        }

        public Task<IReadOnlyList<SysAiEvalRun>> ListBySetAsync(long evalSetId, int limit,
            CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<SysAiEvalRun>>(_rows.Values
                .Where(item => item.EvalSetId == evalSetId)
                .OrderByDescending(static item => item.CreateTime)
                .Take(Math.Max(1, limit))
                .ToList());

        public Task<bool> TryStartAsync(long runId, DateTime nowUtc, CancellationToken ct = default)
        {
            if (!_rows.TryGetValue(runId, out var row) || row.Status != AiEvalRunStatuses.Pending)
            {
                return Task.FromResult(false);
            }

            row.Status = AiEvalRunStatuses.Running;
            row.StartedAt = nowUtc;
            return Task.FromResult(true);
        }

        public Task<bool> CompleteAsync(long runId, string status, int totalCases, int passedCases,
            double avgScore, string? reportJson, string? errorCode, string? errorMessage, DateTime finishedAtUtc,
            CancellationToken ct = default)
        {
            if (!_rows.TryGetValue(runId, out var row) || row.Status != AiEvalRunStatuses.Running
                || !AiEvalRunStatuses.IsValidTransition(row.Status, status))
            {
                return Task.FromResult(false);
            }

            row.Status = status;
            row.TotalCases = totalCases;
            row.PassedCases = passedCases;
            row.AvgScore = avgScore;
            row.ReportJson = reportJson;
            row.ErrorCode = errorCode;
            row.ErrorMessage = errorMessage;
            row.FinishedAt = finishedAtUtc;
            return Task.FromResult(true);
        }
    }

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

    private sealed class FakeCheckpointStore : IAiWorkflowCheckpointStore
    {
        private readonly Dictionary<long, List<SysAiWorkflowCheckpoint>> _byRun = new();

        public void Seed(long runId, params SysAiWorkflowCheckpoint[] rows)
            => _byRun[runId] = rows.ToList();

        public Task<long> AppendAsync(SysAiWorkflowCheckpoint checkpoint, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<SysAiWorkflowCheckpoint?> GetLatestAsync(long runId, CancellationToken ct = default)
            => Task.FromResult(_byRun.TryGetValue(runId, out var rows)
                ? rows.OrderByDescending(static row => row.Cursor).ThenByDescending(static row => row.Id).First()
                : null);

        public Task<IReadOnlyList<SysAiWorkflowCheckpoint>> ListByRunAsync(long runId, CancellationToken ct = default)
            => Task.FromResult(_byRun.TryGetValue(runId, out var rows)
                ? rows.OrderBy(static row => row.Cursor).ToList()
                : (IReadOnlyList<SysAiWorkflowCheckpoint>)[]);
    }
}
