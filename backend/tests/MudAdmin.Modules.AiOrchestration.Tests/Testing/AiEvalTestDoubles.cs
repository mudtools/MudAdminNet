using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Dtos;
using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.Modules.AiOrchestration.Runtime.Eval;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Serialization;

using NSubstitute;

namespace MudAdmin.Modules.AiOrchestration.Tests.Testing;

/// <summary>
/// 评测链离线测试替身：内存评测集/用例/运行/事件/检查点存储与 Fake 执行端口装配，
/// 供回归批跑与图谱收益用例共用，避免每个测试类各写一套内存存储。
/// </summary>
internal static class AiEvalTestDoubles
{
    public const string DefaultInputJson = """{"query":"在吗","variables":{}}""";
    public const string DefaultExpectationJson = """{"expected":"在"}""";

    public static SysAiEvalCase Case(long id, long setId = 0, double threshold = 0.6) => new()
    {
        Id = id,
        SetId = setId,
        Title = $"用例 {id}",
        InputJson = DefaultInputJson,
        ExpectationJson = DefaultExpectationJson,
        Threshold = threshold,
    };

    public static string Canvas(string query, params (string Key, string RawJson)[] variables)
    {
        var canvas = new AiCanvasState { Query = query, AgentId = 1, AgentVersionId = 2 };
        foreach (var (key, rawJson) in variables)
        {
            canvas.SetVariable(key, JsonElementParse(rawJson));
        }

        return canvas.ToJson();
    }

    public static AiExecutionEventRow Row(long seq, string eventType, string nodeId, string payloadJson)
        => new(0, seq, null, eventType, nodeId, payloadJson, DateTime.UnixEpoch);

    public static JsonElement JsonElementParse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    /// <summary>装配评测服务：默认总闸开启、并发上限 2、裁判按模型键返回分数。</summary>
    public static AiEvalService CreateService(
        IAiEvalSetStore sets,
        IAiEvalCaseStore cases,
        IAiEvalRunStore runs,
        IExecutionEventStore events,
        IAiWorkflowCheckpointStore checkpoints,
        IAiEvalExecutionPort executor,
        IAiNodeModelInvoker judge,
        bool enabled = true,
        int maxParallel = 2,
        AiGraphBenefitOptions? benefitOptions = null,
        AiEvalAutoRegressionOptions? autoRegressionOptions = null)
        => new(sets, cases, runs, events, checkpoints, executor, judge,
            Options.Create(new AiReplayOptions
            {
                Enabled = enabled,
                MaxEvalParallel = maxParallel,
                GraphBenefit = benefitOptions ?? new AiGraphBenefitOptions(),
            }),
            Options.Create(autoRegressionOptions ?? new AiEvalAutoRegressionOptions()),
            TimeProvider.System, NullLogger<AiEvalService>.Instance);

    /// <summary>执行一次批跑并返回（服务、运行存储、裁判），用于聚合口径断言。</summary>
    public static async Task<(AiEvalService Service, FakeEvalRunStore Runs, IAiNodeModelInvoker Judge)> SeedBatchAsync(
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

    public static string FormatScore(double score)
        => score.ToString("0.0#", System.Globalization.CultureInfo.InvariantCulture);

    internal sealed class FakeEvalSetStore : IAiEvalSetStore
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
            => Task.FromResult<IReadOnlyList<SysAiEvalSet>>(_rows.Values
                .Where(set => ownerUserId is null || set.OwnerUserId == ownerUserId)
                .OrderByDescending(static set => set.CreateTime)
                .Take(Math.Max(1, limit))
                .ToList());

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

    internal sealed class FakeEvalCaseStore : IAiEvalCaseStore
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

    internal sealed class FakeEvalRunStore : IAiEvalRunStore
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

    internal sealed class FakeEventStore : IExecutionEventStore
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

    internal sealed class FakeCheckpointStore : IAiWorkflowCheckpointStore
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
