using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Contracts.AI;
using MudAdmin.Modules.AiOrchestration;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Runtime.Eval;
using MudAdmin.Modules.AiOrchestration.Tests.Testing;

namespace MudAdmin.Modules.AiOrchestration.Tests.Runtime;

/// <summary>
/// 轨迹装配纯函数、基线漂移分析与自动回归登记用例：
/// 覆盖 FR-3.2/3.3/3.4/3.5 的可单测口径（不触达执行端口与持久化实现）。
/// </summary>
public class AiReplayRegressionTests
{
    [Fact]
    public void 轨迹装配应优先标签并缺省以终端节点输出为期望()
    {
        var run = new AiEvalTraceSource(7788, "问题", null, "用例名");
        var rows = new[]
        {
            AiEvalTestDoubles.Row(1, AiExecutionEventTypes.NodeStarted, "a", """{"nodeId":"a"}"""),
            AiEvalTestDoubles.Row(2, AiExecutionEventTypes.NodeFinished, "a", """{"nodeId":"a","content":"中间输出"}"""),
            AiEvalTestDoubles.Row(3, AiExecutionEventTypes.NodeFinished, "end",
                """{"nodeId":"end","content":"终答","terminal":true}""")
        };

        var evalCase = AiEvalSetBuilder.BuildCasesFromEvents(run, rows);

        Assert.Equal("用例名", evalCase.Title);
        Assert.Equal(7788, evalCase.SourceRunId);
        using var expectation = JsonDocument.Parse(evalCase.ExpectationJson);
        Assert.Equal("终答", expectation.RootElement.GetProperty("expected").GetString());
        using var input = JsonDocument.Parse(evalCase.InputJson);
        Assert.Equal("问题", input.RootElement.GetProperty("query").GetString());
    }

    [Fact]
    public void 轨迹装配应支持人工期望覆盖且标题回退到问题摘要()
    {
        var run = new AiEvalTraceSource(99, "很长的问题描述");
        var evalCase = AiEvalSetBuilder.BuildCasesFromEvents(run,
            [AiEvalTestDoubles.Row(1, AiExecutionEventTypes.NodeFinished, "end",
                """{"nodeId":"end","content":"实际输出","terminal":true}""")],
            "人工期望");

        Assert.Equal("很长的问题描述", evalCase.Title);
        using var expectation = JsonDocument.Parse(evalCase.ExpectationJson);
        Assert.Equal("人工期望", expectation.RootElement.GetProperty("expected").GetString());
    }

    [Fact]
    public void 基线漂移应按用例策略与回放模式对齐并只登记跌破阈值者()
    {
        var baseline = new AiEvalReport(1, DateTime.UnixEpoch,
        [
            new AiEvalStrategyReport("基线", "model-a", 2, 2, 0.8, 10, 10)
        ],
        [
            CaseScore(11, "基线", 0.8),
            CaseScore(12, "基线", 0.9, ReplayMode: "recorded"),
            CaseScore(13, "其他", 0.2)
        ]);

        var current = new[]
        {
            CaseScore(11, "基线", 0.6),
            CaseScore(12, "基线", 0.85, ReplayMode: "recorded"),
            // 同分不同回放模式不与基线对齐，避免误报
            CaseScore(12, "基线", 0.1, ReplayMode: "live"),
            CaseScore(13, "其他", 0.19)
        };

        var regressions = AiEvalRegressionAnalyzer.FindRegressions(baseline, current, 0.1);

        var single = Assert.Single(regressions);
        Assert.Equal(11, single.CaseId);
        Assert.Equal(0.8, single.BaselineScore);
        Assert.Equal(0.6, single.CurrentScore);
        Assert.Equal(0.2, single.Drift);
        Assert.True(AiEvalRegressionAnalyzer.FindRegressions(null, current, 0.1).Count == 0);
        Assert.True(AiEvalRegressionAnalyzer.FindRegressions(baseline, current, double.NaN).Count == 0);
    }

    [Fact]
    public async Task 自动回归开启后应为成功自动运行创建默认集用例并幂等()
    {
        var sets = new AiEvalTestDoubles.FakeEvalSetStore();
        var cases = new AiEvalTestDoubles.FakeEvalCaseStore();
        var events = new AiEvalTestDoubles.FakeEventStore();
        const long runId = 500;
        events.Seed(runId,
            AiEvalTestDoubles.Row(1, AiExecutionEventTypes.NodeFinished, "end",
                """{"nodeId":"end","content":"自动终答","terminal":true}"""));
        var service = new AiEvalAutoRegressionService(sets, cases, events, new AiEvalTestDoubles.FakeCheckpointStore(),
            Options.Create(new AiEvalAutoRegressionOptions { Enabled = true }), TimeProvider.System,
            NullLogger<AiEvalAutoRegressionService>.Instance);
        var run = new SysAiWorkflowRun
        {
            Id = runId,
            Source = SysAiWorkflowRun.SourceAutomation,
            AgentId = 1,
            AgentVersionId = 2,
            Status = AiWorkflowRunStatuses.Succeeded
        };

        await service.RegisterDefaultAsync(run);
        await service.RegisterDefaultAsync(run);

        var evalCase = Assert.Single(cases.All);
        Assert.Equal(runId, evalCase.SourceRunId);
        using var expectation = JsonDocument.Parse(evalCase.ExpectationJson);
        Assert.Equal("自动终答", expectation.RootElement.GetProperty("expected").GetString());
        var set = await sets.GetAsync(evalCase.SetId);
        Assert.Equal(AiEvalAutoRegressionService.DefaultSetName, set!.Name);
        Assert.Null(set.OwnerUserId);
        Assert.Equal(1, set.CasesCount);
    }

    [Fact]
    public async Task 自动回归应对关闭非自动运行与非成功终态直接跳过()
    {
        var sets = new AiEvalTestDoubles.FakeEvalSetStore();
        var cases = new AiEvalTestDoubles.FakeEvalCaseStore();
        var events = new AiEvalTestDoubles.FakeEventStore();
        var disabled = new AiEvalAutoRegressionService(sets, cases, events,
            new AiEvalTestDoubles.FakeCheckpointStore(), Options.Create(new AiEvalAutoRegressionOptions()),
            TimeProvider.System, NullLogger<AiEvalAutoRegressionService>.Instance);
        var chatRun = new SysAiWorkflowRun
        {
            Id = 501,
            Source = SysAiWorkflowRun.SourceChat,
            Status = AiWorkflowRunStatuses.Succeeded
        };
        var failedRun = new SysAiWorkflowRun
        {
            Id = 502,
            Source = SysAiWorkflowRun.SourceAutomation,
            Status = AiWorkflowRunStatuses.Failed
        };

        await disabled.RegisterDefaultAsync(chatRun);
        await disabled.RegisterDefaultAsync(failedRun);

        Assert.Empty(cases.All);
    }

    private static AiEvalCaseScore CaseScore(long caseId, string label, double score,
        string? ReplayMode = null)
        => new(caseId, label, "model-a", score, score >= 0.6, "reason", "Succeeded", 1, 1,
            ReplayMode: ReplayMode);
}
