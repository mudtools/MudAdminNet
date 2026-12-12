using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

using NSubstitute;

using MudAdmin.Api.Contracts.Numbering;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Numbering;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.UnitTests.SystemManagement.Numbering;

/// <summary>取号器：CAS 推进、周期重置、上限、试算不消耗、无流水段不写计数器。</summary>
public class BillCodeGeneratorTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 24, 2, 0, 0, TimeSpan.Zero);

    private static SysBillRule BuildRule(string reset = "none", int width = 4, long start = 1,
        int step = 1, string unique = "Y", long id = 7)
    {
        var rule = SysBillRule.Create("TEST", "测试规则", "business",
        [
            new BillCodeSegment { Kind = "literal", Value = "NO-" },
            new BillCodeSegment { Kind = "serial", Width = width, Start = start, Step = step, Reset = reset }
        ], unique, null, "0", 0, null);
        rule.Id = id;
        return rule;
    }

    private static (BillCodeGenerator Generator, ISysBillRuleRepository Rules,
        ISysBillRuleSequenceRepository Sequences) Build(SysBillRule rule,
        SysBillRuleSequence? state = null)
    {
        var rules = Substitute.For<ISysBillRuleRepository>();
        rules.GetByCodeAsync(rule.RuleCode, Arg.Any<CancellationToken>()).Returns(rule);
        var sequences = Substitute.For<ISysBillRuleSequenceRepository>();
        sequences.GetAsync(rule.Id, Arg.Any<CancellationToken>()).Returns(state);
        var clock = new FakeTimeProvider(Now);
        var generator = new BillCodeGenerator(rules, sequences, clock,
            Options.Create(new DisplayOptions { TimeZone = "UTC" }));
        return (generator, rules, sequences);
    }

    [Fact]
    public async Task 首次取号等于起始值()
    {
        var rule = BuildRule();
        var (generator, _, sequences) = Build(rule, new SysBillRuleSequence { RuleId = 7, CurrentValue = 0 });
        sequences.TryAdvanceAsync(7, 0, "", 1, "", Arg.Any<CancellationToken>()).Returns(1);

        var result = await generator.NextAsync(new BillCodeRequest("test"));

        Assert.Equal("NO-0001", result.Code);
        Assert.Equal(1, result.Serial);
        Assert.Equal("", result.Period);
        await sequences.Received(1).TryAdvanceAsync(7, 0, "", 1, "", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 同周期按步长递增()
    {
        var rule = BuildRule(step: 2);
        var (generator, _, sequences) = Build(rule, new SysBillRuleSequence { RuleId = 7, CurrentValue = 5 });
        sequences.TryAdvanceAsync(7, 5, "", 7, "", Arg.Any<CancellationToken>()).Returns(1);

        var result = await generator.NextAsync(new BillCodeRequest("TEST"));

        Assert.Equal("NO-0007", result.Code);
    }

    [Fact]
    public async Task 跨周期从起始值重新开始()
    {
        var rule = BuildRule(reset: "daily");
        var (generator, _, sequences) = Build(rule,
            new SysBillRuleSequence { RuleId = 7, CurrentValue = 99, CurrentPeriod = "20261123" });
        sequences.TryAdvanceAsync(7, 99, "20261123", 1, "20261124", Arg.Any<CancellationToken>()).Returns(1);

        var result = await generator.NextAsync(new BillCodeRequest("TEST"));

        Assert.Equal("NO-0001", result.Code);
        Assert.Equal("20261124", result.Period);
    }

    [Fact]
    public async Task CAS冲突时重读重试()
    {
        var rule = BuildRule();
        var (generator, _, sequences) = Build(rule, new SysBillRuleSequence { RuleId = 7, CurrentValue = 0 });
        sequences.TryAdvanceAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<string>(),
            Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(0, 1);

        var result = await generator.NextAsync(new BillCodeRequest("TEST"));

        Assert.Equal("NO-0001", result.Code);
        await sequences.Received(2).TryAdvanceAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<string>(),
            Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 超上限抛业务异常且不写库()
    {
        var rule = BuildRule(width: 1, start: 9);
        var (generator, _, sequences) = Build(rule, new SysBillRuleSequence { RuleId = 7, CurrentValue = 9 });

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await generator.NextAsync(new BillCodeRequest("TEST")));

        Assert.Contains("1 位上限", ex.Message);
        await sequences.DidNotReceive().TryAdvanceAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<string>(),
            Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 停用规则拒绝取号()
    {
        var rule = BuildRule();
        rule.ChangeStatus("1");
        var (generator, _, _) = Build(rule, new SysBillRuleSequence { RuleId = 7 });

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await generator.NextAsync(new BillCodeRequest("TEST")));

        Assert.Contains("已停用", ex.Message);
    }

    [Fact]
    public async Task 试算不消耗流水()
    {
        var rule = BuildRule();
        var (generator, _, sequences) = Build(rule, new SysBillRuleSequence { RuleId = 7, CurrentValue = 5 });

        var preview = await generator.PreviewAsync("TEST");

        Assert.Equal("NO-0006", preview.Code);
        Assert.Equal(6, preview.Serial);
        Assert.Empty(preview.MissingVariables);
        await sequences.DidNotReceive().TryAdvanceAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<string>(),
            Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 无流水段模板不读计数器()
    {
        var rule = SysBillRule.Create("DATEONLY", "纯日期", "system",
        [
            new BillCodeSegment { Kind = "date", Format = "yyyyMMdd" }
        ], "N", null, "0", 0, null);
        rule.Id = 8;
        var rules = Substitute.For<ISysBillRuleRepository>();
        rules.GetByCodeAsync("DATEONLY", Arg.Any<CancellationToken>()).Returns(rule);
        var sequences = Substitute.For<ISysBillRuleSequenceRepository>();
        var generator = new BillCodeGenerator(rules, sequences, new FakeTimeProvider(Now),
            Options.Create(new DisplayOptions { TimeZone = "UTC" }));

        var result = await generator.NextAsync(new BillCodeRequest("DATEONLY"));

        Assert.Equal("20261124", result.Code);
        Assert.Equal(0, result.Serial);
        await sequences.DidNotReceive().GetAsync(Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 计数器缺失抛业务异常()
    {
        var rule = BuildRule();
        var (generator, _, sequences) = Build(rule);
        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await generator.NextAsync(new BillCodeRequest("TEST")));

        Assert.Contains("计数器缺失", ex.Message);
        await sequences.DidNotReceive().TryAdvanceAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<string>(),
            Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 连续冲突五次后抛并发冲突()
    {
        var rule = BuildRule();
        var (generator, _, sequences) = Build(rule, new SysBillRuleSequence { RuleId = 7, CurrentValue = 0 });
        sequences.TryAdvanceAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<string>(),
            Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(0);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(async () =>
            await generator.NextAsync(new BillCodeRequest("TEST")));

        await sequences.Received(5).TryAdvanceAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<string>(),
            Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void 初始计数器等于起始值减步长()
    {
        var rule = BuildRule(start: 100, step: 5);
        var sequence = SysBillRuleSequence.CreateInitial(rule);
        Assert.Equal(7, sequence.RuleId);
        Assert.Equal(95, sequence.CurrentValue);
        Assert.Equal(string.Empty, sequence.CurrentPeriod);
    }
}
