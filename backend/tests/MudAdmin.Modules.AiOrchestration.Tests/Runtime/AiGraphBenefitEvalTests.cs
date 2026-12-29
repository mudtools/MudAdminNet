using System.Text.Json;

using NSubstitute;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration;
using MudAdmin.Modules.AiOrchestration.Application.Ports;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.Modules.AiOrchestration.Runtime.Eval;
using MudAdmin.Modules.AiOrchestration.Tests.Testing;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.AiOrchestration.Tests.Runtime;

/// <summary>
/// 图谱收益评测用例（FR-D.7 / R3）：复用回归评测链在基线与图谱策略间量化多跳问题占比、
/// 答案质量增益与引用准确率，达阈值才允许默认推荐开启图谱；结论随运行报告留档。
/// </summary>
public class AiGraphBenefitEvalTests
{
    private const string BaselineLabel = "基线";
    private const string GraphLabel = "图谱";

    [Fact]
    public async Task 收益达标应推荐开启并将结论写入运行报告留档()
    {
        var (service, runs, judge) = RunBenefitAsync(
            judgeScores: new Dictionary<string, double> { ["model-a"] = 0.5, ["model-b"] = 0.9 },
            graphCitationAccuracy: 0.8);

        var summary = await service.RunGraphBenefitAsync(1,
            new AiEvalStrategy(BaselineLabel, "model-a"),
            new AiEvalStrategy(GraphLabel, "model-b", CitationFocused: true),
            [11]);

        Assert.True(summary.Recommended);
        Assert.Equal(2, summary.TotalCases);
        Assert.Equal(1, summary.MultiHopCases);
        Assert.Equal(0.5, summary.MultiHopRatio, precision: 4);
        Assert.Equal(0.5, summary.BaselineAnswerQuality, precision: 4);
        Assert.Equal(0.9, summary.GraphAnswerQuality, precision: 4);
        Assert.Equal(0.4, summary.AnswerQualityLift, precision: 4);
        Assert.Equal(0.8, summary.GraphCitationAccuracy!.Value, precision: 4);

        // 留档：终态运行的 report_json 必须带 GraphBenefit 段，包含全部量化指标与结论。
        var run = Assert.Single(runs.All);
        Assert.Equal(AiEvalRunStatuses.Succeeded, run.Status);
        using var document = JsonDocument.Parse(run.ReportJson!);
        var benefit = document.RootElement.GetProperty("graphBenefit");
        Assert.Equal(JsonValueKind.True, benefit.GetProperty("recommended").ValueKind);
        Assert.Equal(0.5, benefit.GetProperty("multiHopRatio").GetDouble(), 4);
        Assert.Equal(0.4, benefit.GetProperty("answerQualityLift").GetDouble(), 4);
        Assert.Equal(0.8, benefit.GetProperty("graphCitationAccuracy").GetDouble(), 4);

        // 引用准确率只对图谱策略索取：基线不注入该口径。
        await judge.Received(2).InvokeAsync(Arg.Is<AiNodeModelRequest>(request =>
            request.ModelKey == "model-b"
            && request.SystemInstruction.Contains("citationAccuracy", StringComparison.Ordinal)),
            Arg.Any<CancellationToken>());
        await judge.DidNotReceive().InvokeAsync(Arg.Is<AiNodeModelRequest>(request =>
            request.ModelKey == "model-a"
            && request.SystemInstruction.Contains("citationAccuracy", StringComparison.Ordinal)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 答案质量增益不足应不推荐且理由可追踪()
    {
        var (service, _, _) = RunBenefitAsync(
            judgeScores: new Dictionary<string, double> { ["model-a"] = 0.5, ["model-b"] = 0.55 },
            graphCitationAccuracy: 0.9);

        var summary = await service.RunGraphBenefitAsync(1,
            new AiEvalStrategy(BaselineLabel, "model-a"),
            new AiEvalStrategy(GraphLabel, "model-b", CitationFocused: true),
            [11]);

        Assert.False(summary.Recommended);
        Assert.Contains("答案质量增益", summary.VerdictReason);
        Assert.DoesNotContain("可默认推荐", summary.VerdictReason);
    }

    [Fact]
    public async Task 裁判未给出引用准确率应不推荐()
    {
        var (service, _, _) = RunBenefitAsync(
            judgeScores: new Dictionary<string, double> { ["model-a"] = 0.5, ["model-b"] = 0.95 },
            graphCitationAccuracy: null);

        var summary = await service.RunGraphBenefitAsync(1,
            new AiEvalStrategy(BaselineLabel, "model-a"),
            new AiEvalStrategy(GraphLabel, "model-b", CitationFocused: true),
            [11]);

        Assert.False(summary.Recommended);
        Assert.Null(summary.GraphCitationAccuracy);
        Assert.Contains("引用准确率", summary.VerdictReason);
    }

    [Fact]
    public async Task 多跳样本不足应不推荐()
    {
        var (service, _, _) = RunBenefitAsync(
            judgeScores: new Dictionary<string, double> { ["model-a"] = 0.5, ["model-b"] = 0.95 },
            graphCitationAccuracy: 0.9);

        var summary = await service.RunGraphBenefitAsync(1,
            new AiEvalStrategy(BaselineLabel, "model-a"),
            new AiEvalStrategy(GraphLabel, "model-b", CitationFocused: true),
            []);

        Assert.False(summary.Recommended);
        Assert.Equal(0, summary.MultiHopRatio);
        Assert.Contains("多跳问题占比", summary.VerdictReason);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task 总闸或收益闸关闭应拒绝发起且不落运行(bool replayEnabled, bool benefitEnabled)
    {
        var setStore = new AiEvalTestDoubles.FakeEvalSetStore();
        setStore.Seed(new SysAiEvalSet { Name = "集", AgentId = 1, AgentVersionId = 2 });
        var caseStore = new AiEvalTestDoubles.FakeEvalCaseStore();
        caseStore.Seed(AiEvalTestDoubles.Case(11, setId: 1));
        var runs = new AiEvalTestDoubles.FakeEvalRunStore();

        var service = AiEvalTestDoubles.CreateService(setStore, caseStore, runs,
            new AiEvalTestDoubles.FakeEventStore(), new AiEvalTestDoubles.FakeCheckpointStore(),
            Substitute.For<IAiEvalExecutionPort>(), Substitute.For<IAiNodeModelInvoker>(),
            enabled: replayEnabled,
            benefitOptions: new AiGraphBenefitOptions { Enabled = benefitEnabled });

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RunGraphBenefitAsync(1,
            new AiEvalStrategy(BaselineLabel, "model-a"),
            new AiEvalStrategy(GraphLabel, "model-b"),
            [11]));
        Assert.Empty(runs.All);
    }

    private static (AiEvalService Service, AiEvalTestDoubles.FakeEvalRunStore Runs,
        IAiNodeModelInvoker Judge) RunBenefitAsync(Dictionary<string, double> judgeScores,
        double? graphCitationAccuracy)
    {
        var setStore = new AiEvalTestDoubles.FakeEvalSetStore();
        var set = setStore.Seed(new SysAiEvalSet { Name = "图谱收益集", AgentId = 1, AgentVersionId = 2 });
        var caseStore = new AiEvalTestDoubles.FakeEvalCaseStore();
        foreach (var id in new[] { 11L, 12L })
        {
            caseStore.Seed(AiEvalTestDoubles.Case(id, setId: set.Id));
        }

        var executor = Substitute.For<IAiEvalExecutionPort>();
        executor.ExecuteAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<AiEvalCaseInput>(),
                Arg.Any<AiEvalStrategy>(), Arg.Any<CancellationToken>())
            .Returns(new AiEvalExecutionResult("Succeeded", "回答", null, 7, 3));

        var judge = Substitute.For<IAiNodeModelInvoker>();
        judge.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var modelKey = call.Arg<AiNodeModelRequest>().ModelKey;
                var score = judgeScores.TryGetValue(modelKey, out var value) ? value : 0.8;
                var citation = modelKey == "model-b" && graphCitationAccuracy.HasValue
                    ? $",\"citationAccuracy\":{graphCitationAccuracy.Value:0.0#}"
                    : "";
                var content = $"{{\"score\":{score:0.0#},\"reason\":\"ok\"{citation}}}";
                return new AiNodeModelResult(content, null, 1, 1, modelKey, null, BudgetExceeded: false);
            });

        var runs = new AiEvalTestDoubles.FakeEvalRunStore();
        var service = AiEvalTestDoubles.CreateService(setStore, caseStore, runs,
            new AiEvalTestDoubles.FakeEventStore(), new AiEvalTestDoubles.FakeCheckpointStore(),
            executor, judge, enabled: true);

        return (service, runs, judge);
    }
}

