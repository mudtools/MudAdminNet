using NSubstitute;

using MudAdmin.Api.Contracts.Commands;
using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Numbering;

namespace MudAdmin.UnitTests.SystemManagement.Numbering;

/// <summary>规则聚合不变量与规则命令（已发号冻结、删除/重置守卫）。</summary>
public class SysBillRuleTests
{
    private static SysBillRule BuildRule(string reset = "daily", int width = 4, string unique = "Y", long id = 7,
        string code = "TEST")
    {
        var rule = SysBillRule.Create(code, "测试规则", "business",
        [
            new BillCodeSegment { Kind = "literal", Value = "NO-" },
            new BillCodeSegment { Kind = "serial", Width = width, Start = 1, Step = 1, Reset = reset }
        ], unique, null, "0", 0, null);
        rule.Id = id;
        return rule;
    }

    private static List<BillCodeSegment> Segments(string reset = "daily", int width = 4,
        long start = 1, int step = 1)
        => [
            new BillCodeSegment { Kind = "literal", Value = "NO-" },
            new BillCodeSegment { Kind = "serial", Width = width, Start = start, Step = step, Reset = reset }
        ];

    [Fact]
    public void 编码归一为大写且非法编码拒绝()
    {
        var rule = BuildRule();
        Assert.Equal("TEST", rule.RuleCode);
        Assert.Throws<DomainException>(() => SysBillRule.NormalizeCode("1ABC"));
        Assert.Throws<DomainException>(() => SysBillRule.NormalizeCode("AB"));
    }

    [Fact]
    public void 已发号后禁改重置周期()
    {
        var rule = BuildRule();
        var ex = Assert.Throws<DomainException>(() =>
            rule.UpdateDetails("测试规则", "business", Segments("monthly"), "Y", null, "0", 0, null,
                hasIssued: true));
        Assert.Contains("重置周期", ex.Message);
    }

    [Fact]
    public void 已发号后禁缩流水位数()
    {
        var rule = BuildRule();
        var ex = Assert.Throws<DomainException>(() =>
            rule.UpdateDetails("测试规则", "business", Segments(width: 3), "Y", null, "0", 0, null,
                hasIssued: true));
        Assert.Contains("缩小流水位数", ex.Message);
    }

    [Fact]
    public void 已发号后禁改唯一标志()
    {
        var rule = BuildRule();
        var ex = Assert.Throws<DomainException>(() =>
            rule.UpdateDetails("测试规则", "business", Segments(), "N", null, "0", 0, null, hasIssued: true));
        Assert.Contains("唯一标志", ex.Message);
    }

    [Fact]
    public void 未发号允许调整流水语义()
    {
        var rule = BuildRule();
        rule.UpdateDetails("测试规则", "业务单据", Segments("monthly", 5), "Y", null, "0", 1, "备注",
            hasIssued: false);
        Assert.Equal("monthly", rule.Template.SerialReset);
        Assert.Equal(5, rule.Template.SerialWidth);
        Assert.Equal("业务单据", rule.Category);
    }

    [Fact]
    public void 唯一规则必须含流水且禁随机()
    {
        Assert.Throws<DomainException>(() => SysBillRule.Create("R1", "规则", null,
        [
            new BillCodeSegment { Kind = "uuid" }
        ], "Y", null, "0", 0, null));
    }

    [Fact]
    public async Task 删除已发号规则被拒且不落库()
    {
        var rule = BuildRule();
        var repository = Substitute.For<ISysBillRuleRepository>();
        repository.GetByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([rule]);
        var sequences = Substitute.For<ISysBillRuleSequenceRepository>();
        sequences.GetAsync(7, Arg.Any<CancellationToken>())
            .Returns(new SysBillRuleSequence { RuleId = 7, CurrentValue = 1 });
        var handler = new DeleteSysBillRuleCommandHandler(repository, sequences);

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new DeleteSysBillRuleCommand([7]), CancellationToken.None));

        Assert.Contains("已产生流水号", ex.Message);
        await repository.DidNotReceive().DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 已被已发布表单引用的规则禁止删除()
    {
        var rule = BuildRule();
        var repository = Substitute.For<ISysBillRuleRepository>();
        repository.GetByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([rule]);
        repository.IsReferencedByPublishedFormAsync(rule.RuleCode, Arg.Any<CancellationToken>()).Returns(true);
        var sequences = Substitute.For<ISysBillRuleSequenceRepository>();
        sequences.GetAsync(7, Arg.Any<CancellationToken>())
            .Returns(new SysBillRuleSequence { RuleId = 7, CurrentValue = 0 });
        var handler = new DeleteSysBillRuleCommandHandler(repository, sequences);

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new DeleteSysBillRuleCommand([7]), CancellationToken.None));

        Assert.Contains("已被在线表单引用", ex.Message);
    }

    [Fact]
    public async Task 唯一规则禁止重置流水()
    {
        var rule = BuildRule();
        var repository = Substitute.For<ISysBillRuleRepository>();
        repository.GetAsync(7, Arg.Any<CancellationToken>()).Returns(rule);
        var sequences = Substitute.For<ISysBillRuleSequenceRepository>();
        var handler = new ResetSysBillRuleSequenceCommandHandler(repository, sequences);

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new ResetSysBillRuleSequenceCommand(new SysBillRuleResetBo
            {
                Id = 7,
                Reason = "测试重置"
            }), CancellationToken.None));

        Assert.Contains("禁止重置", ex.Message);
        await sequences.DidNotReceive().ResetAsync(Arg.Any<long>(), Arg.Any<long>(), Arg.Any<string>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 非唯一规则重置回起始值减步长()
    {
        var rule = BuildRule(unique: "N");
        var repository = Substitute.For<ISysBillRuleRepository>();
        repository.GetAsync(7, Arg.Any<CancellationToken>()).Returns(rule);
        var sequences = Substitute.For<ISysBillRuleSequenceRepository>();
        sequences.GetAsync(7, Arg.Any<CancellationToken>())
            .Returns(new SysBillRuleSequence { RuleId = 7, CurrentValue = 42 });
        var handler = new ResetSysBillRuleSequenceCommandHandler(repository, sequences);

        await handler.Handle(new ResetSysBillRuleSequenceCommand(new SysBillRuleResetBo
        {
            Id = 7,
            Reason = "测试重置"
        }), CancellationToken.None);

        await sequences.Received(1).ResetAsync(7, 0, "", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 系统内置规则禁止删除()
    {
        var rule = BuildRule(code: SystemBillRuleCodes.Document);
        var repository = Substitute.For<ISysBillRuleRepository>();
        repository.GetByIdsAsync(Arg.Any<IReadOnlyCollection<long>>(), Arg.Any<CancellationToken>())
            .Returns([rule]);
        var handler = new DeleteSysBillRuleCommandHandler(repository,
            Substitute.For<ISysBillRuleSequenceRepository>());

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new DeleteSysBillRuleCommand([7]), CancellationToken.None));

        Assert.Contains("系统内置", ex.Message);
        await repository.DidNotReceive().DeleteAsync(Arg.Any<IReadOnlyCollection<long>>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 系统内置规则禁止停用()
    {
        var rule = BuildRule(code: SystemBillRuleCodes.Document);
        var repository = Substitute.For<ISysBillRuleRepository>();
        repository.GetAsync(7, Arg.Any<CancellationToken>()).Returns(rule);
        var handler = new ChangeSysBillRuleStatusCommandHandler(repository);

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new ChangeSysBillRuleStatusCommand(7, "1", 1), CancellationToken.None));

        Assert.Contains("不允许停用", ex.Message);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<SysBillRule>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 系统内置规则禁止修改模板与唯一标志()
    {
        var rule = BuildRule(code: SystemBillRuleCodes.Document);
        var repository = Substitute.For<ISysBillRuleRepository>();
        repository.GetAsync(7, Arg.Any<CancellationToken>()).Returns(rule);
        var handler = new UpdateSysBillRuleCommandHandler(repository,
            Substitute.For<ISysBillRuleSequenceRepository>());

        var templateError = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysBillRuleCommand(new SysBillRuleBo
            {
                Id = 7,
                RuleCode = SystemBillRuleCodes.Document,
                RuleName = "文档编号",
                Segments = Segments(width: 5),
                UniqueFlag = "Y",
                Status = "0",
                Version = 1
            }), CancellationToken.None));
        Assert.Contains("模板不允许修改", templateError.Message);

        var uniqueError = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysBillRuleCommand(new SysBillRuleBo
            {
                Id = 7,
                RuleCode = SystemBillRuleCodes.Document,
                RuleName = "文档编号",
                Segments = Segments(),
                UniqueFlag = "N",
                Status = "0",
                Version = 1
            }), CancellationToken.None));
        Assert.Contains("唯一标志不允许修改", uniqueError.Message);
        await repository.DidNotReceive().UpdateAsync(Arg.Any<SysBillRule>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 修改编码被拒()
    {
        var rule = BuildRule();
        var repository = Substitute.For<ISysBillRuleRepository>();
        repository.GetAsync(7, Arg.Any<CancellationToken>()).Returns(rule);
        var handler = new UpdateSysBillRuleCommandHandler(repository,
            Substitute.For<ISysBillRuleSequenceRepository>());

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new UpdateSysBillRuleCommand(new SysBillRuleBo
            {
                Id = 7,
                RuleCode = "OTHER",
                RuleName = "测试规则",
                Segments = Segments(),
                UniqueFlag = "Y",
                Status = "0",
                Version = 1
            }), CancellationToken.None));

        Assert.Contains("编码创建后不允许修改", ex.Message);
    }
}
