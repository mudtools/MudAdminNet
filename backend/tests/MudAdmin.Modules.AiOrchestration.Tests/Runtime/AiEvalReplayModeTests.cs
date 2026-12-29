using System.Text.Json;

using MudAdmin.Api.Contracts.Ai;
using MudAdmin.Modules.AiOrchestration.Domain;
using MudAdmin.Modules.AiOrchestration.Runtime;
using MudAdmin.Modules.AiOrchestration.Runtime.Eval;
using MudAdmin.Modules.AiOrchestration.Tests.Testing;
using MudAdmin.SharedKernel.Serialization;

using NSubstitute;

namespace MudAdmin.Modules.AiOrchestration.Tests.Runtime;

/// <summary>评测 ReplayMode 入口校验、报告维度回填与 PayloadMaxBytes 配置边界用例。</summary>
public class AiEvalReplayModeTests
{
    [Theory]
    [InlineData("freeze")]
    [InlineData("LIVE")]
    [InlineData("")]
    public async Task 非法ReplayMode应在批跑入口拒绝且不创建评测运行(string mode)
    {
        var runs = new AiEvalTestDoubles.FakeEvalRunStore();
        var setStore = new AiEvalTestDoubles.FakeEvalSetStore();
        var set = setStore.Seed(new SysAiEvalSet { Name = "集", AgentId = 1, AgentVersionId = 2 });
        var caseStore = new AiEvalTestDoubles.FakeEvalCaseStore();
        caseStore.Seed(AiEvalTestDoubles.Case(1, set.Id));
        var service = AiEvalTestDoubles.CreateService(setStore, caseStore, runs,
            new AiEvalTestDoubles.FakeEventStore(), new AiEvalTestDoubles.FakeCheckpointStore(),
            Substitute.For<IAiEvalExecutionPort>(), Substitute.For<IAiNodeModelInvoker>());

        await Assert.ThrowsAsync<ArgumentException>(() => service.BatchRunAsync(set.Id,
            [new AiEvalStrategy("坏策略", "model-a", mode)]));

        Assert.Empty(runs.All);
    }

    [Fact]
    public async Task 图谱收益策略含非法ReplayMode应抛参数异常()
    {
        var service = AiEvalTestDoubles.CreateService(
            new AiEvalTestDoubles.FakeEvalSetStore(), new AiEvalTestDoubles.FakeEvalCaseStore(),
            new AiEvalTestDoubles.FakeEvalRunStore(), new AiEvalTestDoubles.FakeEventStore(),
            new AiEvalTestDoubles.FakeCheckpointStore(), Substitute.For<IAiEvalExecutionPort>(),
            Substitute.For<IAiNodeModelInvoker>());

        await Assert.ThrowsAsync<ArgumentException>(() => service.RunGraphBenefitAsync(1,
            new AiEvalStrategy("基线", "model-a"), new AiEvalStrategy("图谱", "model-b", "invalid"), []));
    }

    [Fact]
    public async Task live与recorded策略报告应携带各自ReplayMode并透传引用开关()
    {
        var executor = Substitute.For<IAiEvalExecutionPort>();
        executor.ExecuteAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<AiEvalCaseInput>(),
                Arg.Any<AiEvalStrategy>(), Arg.Any<CancellationToken>())
            .Returns(new AiEvalExecutionResult("Succeeded", "回放回答", null, 5, 2));
        var judge = Substitute.For<IAiNodeModelInvoker>();
        judge.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => new AiNodeModelResult("""{"score":0.9,"reason":"好"}""", null, 1, 1,
                call.Arg<AiNodeModelRequest>().ModelKey, null, false));

        var setStore = new AiEvalTestDoubles.FakeEvalSetStore();
        var set = setStore.Seed(new SysAiEvalSet { Name = "对比集", AgentId = 1, AgentVersionId = 2 });
        var caseStore = new AiEvalTestDoubles.FakeEvalCaseStore();
        caseStore.Seed(AiEvalTestDoubles.Case(1, set.Id));
        var runs = new AiEvalTestDoubles.FakeEvalRunStore();
        var service = AiEvalTestDoubles.CreateService(setStore, caseStore, runs,
            new AiEvalTestDoubles.FakeEventStore(), new AiEvalTestDoubles.FakeCheckpointStore(),
            executor, judge);

        var completed = await service.BatchRunAsync(set.Id,
        [
            new AiEvalStrategy("在线", "model-a", AiEvalReplayModes.Live, CitationFocused: true),
            new AiEvalStrategy("录制", "model-a", AiEvalReplayModes.Recorded)
        ]);

        Assert.Equal(AiEvalRunStatuses.Succeeded, completed.Status);
        var report = JsonSerializer.Deserialize<AiEvalReport>(completed.ReportJson!, JsonDefaults.Storage)!;
        Assert.Equal(2, report.Strategies.Count);
        var live = Assert.Single(report.Strategies, static item => item.Label == "在线");
        var recorded = Assert.Single(report.Strategies, static item => item.Label == "录制");
        Assert.Equal(AiEvalReplayModes.Live, live.ReplayMode);
        Assert.Equal(AiEvalReplayModes.Recorded, recorded.ReplayMode);
        Assert.All(report.Cases, item => Assert.NotNull(item.ReplayMode));
        Assert.Equal(AiEvalReplayModes.Live, report.Cases.First(item => item.StrategyLabel == "在线").ReplayMode);
        Assert.Equal(AiEvalReplayModes.Recorded, report.Cases.First(item => item.StrategyLabel == "录制").ReplayMode);

        await executor.Received(1).ExecuteAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<AiEvalCaseInput>(),
            Arg.Is<AiEvalStrategy>(s => s.CitationFocused && s.ReplayMode == AiEvalReplayModes.Live),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 同名策略跑live与recorded应在报告里分成两行各自保留ReplayMode()
    {
        var executor = Substitute.For<IAiEvalExecutionPort>();
        executor.ExecuteAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<AiEvalCaseInput>(),
                Arg.Any<AiEvalStrategy>(), Arg.Any<CancellationToken>())
            .Returns(new AiEvalExecutionResult("Succeeded", "回答", null, 5, 2));
        var judge = Substitute.For<IAiNodeModelInvoker>();
        judge.InvokeAsync(Arg.Any<AiNodeModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(call => new AiNodeModelResult("""{"score":0.8,"reason":"好"}""", null, 1, 1,
                call.Arg<AiNodeModelRequest>().ModelKey, null, false));

        var setStore = new AiEvalTestDoubles.FakeEvalSetStore();
        var set = setStore.Seed(new SysAiEvalSet { Name = "同名对比集", AgentId = 1, AgentVersionId = 2 });
        var caseStore = new AiEvalTestDoubles.FakeEvalCaseStore();
        caseStore.Seed(AiEvalTestDoubles.Case(1, set.Id));
        var runs = new AiEvalTestDoubles.FakeEvalRunStore();
        var service = AiEvalTestDoubles.CreateService(setStore, caseStore, runs,
            new AiEvalTestDoubles.FakeEventStore(), new AiEvalTestDoubles.FakeCheckpointStore(),
            executor, judge);

        var completed = await service.BatchRunAsync(set.Id,
        [
            new AiEvalStrategy("默认", "model-a", AiEvalReplayModes.Live),
            new AiEvalStrategy("默认", "model-a", AiEvalReplayModes.Recorded)
        ]);

        var report = JsonSerializer.Deserialize<AiEvalReport>(completed.ReportJson!, JsonDefaults.Storage)!;
        Assert.Equal(2, report.Strategies.Count);
        Assert.Contains(report.Strategies, item => item.Label == "默认" && item.ReplayMode == AiEvalReplayModes.Live);
        Assert.Contains(report.Strategies, item => item.Label == "默认" && item.ReplayMode == AiEvalReplayModes.Recorded);
        Assert.Equal(2, report.Cases.Count(item => item.StrategyLabel == "默认"));
    }

    [Fact]
    public void PayloadMaxBytes默认值与上下界校验应生效()
    {
        Assert.Equal(65536, new AiReplayOptions().PayloadMaxBytes);
        Assert.Null(new AiReplayOptions { PayloadMaxBytes = 1024 }.GetValidationError());
        Assert.Null(new AiReplayOptions { PayloadMaxBytes = 1048576 }.GetValidationError());
        Assert.NotNull(new AiReplayOptions { PayloadMaxBytes = 1023 }.GetValidationError());
        Assert.NotNull(new AiReplayOptions { PayloadMaxBytes = 1048577 }.GetValidationError());
    }
}
