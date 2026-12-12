using MudAdmin.Api.Contracts.Dtos.System;
using MudAdmin.Application.System;
using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.UnitTests.SystemManagement.Config;

/// <summary>
/// 业务敏感词规则不变量与命令 Handler 校验（离线，仓储用内存桩）：
/// 归一化、别名标记、时间窗；新增/修改的唯一性与交叉冲突；CAS 冲突。
/// </summary>
public class SysSensitiveTermRuleTests
{
    [Fact]
    public void 创建应归一化术语别名与豁免列表()
    {
        var entity = SysSensitiveTermRule.Create(" 通信工程 ", " #TXGC# ", true, null, null,
            " admin, admin , audit ", " p1 , p1", " 备注 ");

        Assert.Equal("通信工程", entity.Term);
        Assert.Equal("#TXGC#", entity.Alias);
        Assert.Equal("admin,audit", entity.ExemptRoleKeys);
        Assert.Equal("p1", entity.ExemptPerms);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    [InlineData("TXGC")]
    [InlineData("P W GC")]
    public void 非法别名应被拒绝(string? alias)
    {
        Assert.Throws<DomainException>(() =>
            SysSensitiveTermRule.Create("通信工程", alias, true, null, null, null, null, null));
    }

    [Fact]
    public void 超长术语应被拒绝()
    {
        var term = new string('术', SysSensitiveTermRule.MaxTermLength + 1);
        Assert.Throws<DomainException>(() =>
            SysSensitiveTermRule.Create(term, "#T#", true, null, null, null, null, null));
    }

    [Fact]
    public void 时间窗终点必须晚于起点()
    {
        var from = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc);
        Assert.Throws<DomainException>(() =>
            SysSensitiveTermRule.Create("通信工程", "#TXGC#", true, from, from, null, null, null));
    }

    [Fact]
    public void 生效判定应含起点不含终点且受总开关控制()
    {
        var from = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc);
        var to = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        var entity = SysSensitiveTermRule.Create("通信工程", "#TXGC#", true, from, to, null, null, null);

        Assert.False(entity.IsEffectiveAt(from.AddTicks(-1)));
        Assert.True(entity.IsEffectiveAt(from));
        Assert.True(entity.IsEffectiveAt(to.AddTicks(-1)));
        Assert.False(entity.IsEffectiveAt(to));

        entity.SetEnabled(false);
        Assert.False(entity.IsEffectiveAt(from));
    }

    [Fact]
    public async Task 新增应拒绝重复术语()
    {
        var repository = new FakeRepository(Existing("通信工程", "#TXGC#"));
        var handler = new AddSysSensitiveTermRuleCommandHandler(repository);

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysSensitiveTermRuleCommand(Bo("通信工程", "#OTHER#")), default));

        Assert.Contains("已存在", ex.Message);
        Assert.DoesNotContain(repository.Items, item => item.Alias == "#OTHER#");
    }

    [Fact]
    public async Task 新增应拒绝术语与既有别名交叉冲突()
    {
        var repository = new FakeRepository(Existing("通信工程", "#TXGC#"));
        var handler = new AddSysSensitiveTermRuleCommandHandler(repository);

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await handler.Handle(new AddSysSensitiveTermRuleCommand(Bo("#TXGC#", "#OTHER#")), default));

        Assert.Contains("别名冲突", ex.Message);
    }

    [Fact]
    public async Task 修改应排除自身并允许保留原值()
    {
        var existing = Existing("通信工程", "#TXGC#");
        var repository = new FakeRepository(existing);
        var handler = new UpdateSysSensitiveTermRuleCommandHandler(repository);

        await handler.Handle(new UpdateSysSensitiveTermRuleCommand(Bo("通信工程", "#TXGC#", existing.RuleId,
            existing.Version)), default);

        Assert.Equal(1, repository.UpdateCalls);
    }

    [Fact]
    public async Task 修改遇到CAS失败应抛出冲突()
    {
        var existing = Existing("通信工程", "#TXGC#");
        var repository = new FakeRepository(existing) { UpdateResult = false };
        var handler = new UpdateSysSensitiveTermRuleCommandHandler(repository);

        await Assert.ThrowsAsync<ConcurrencyConflictException>(async () =>
            await handler.Handle(new UpdateSysSensitiveTermRuleCommand(Bo("通信工程二期", "#TXGC2#", existing.RuleId,
                existing.Version)), default));
    }

    private static SysSensitiveTermRuleBo Bo(string term, string alias, long? ruleId = null, int? version = null)
        => new()
        {
            RuleId = ruleId,
            Term = term,
            Alias = alias,
            Enabled = true,
            Version = version
        };

    private static SysSensitiveTermRule Existing(string term, string alias)
    {
        var entity = SysSensitiveTermRule.Create(term, alias, true, null, null, null, null, null);
        entity.RuleId = 1;
        entity.Version = 3;
        return entity;
    }

    private sealed class FakeRepository : ISysSensitiveTermRuleRepository
    {
        public FakeRepository(params SysSensitiveTermRule[] seed) => Items = [.. seed];

        public List<SysSensitiveTermRule> Items { get; }

        public bool UpdateResult { get; init; } = true;

        public int UpdateCalls { get; private set; }

        public Task<SysSensitiveTermRule?> GetAsync(long ruleId, CancellationToken ct = default)
            => Task.FromResult(Items.FirstOrDefault(item => item.RuleId == ruleId));

        public Task<bool> ExistsTermAsync(string term, long? excludeId = null, CancellationToken ct = default)
            => Task.FromResult(Items.Any(item => item.RuleId != excludeId && item.Term == term));

        public Task<bool> ExistsAliasAsync(string aliasValue, long? excludeId = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult(Items.Any(item => item.RuleId != excludeId && item.Alias == aliasValue));

        public Task<bool> ExistsTermOrAliasAsync(string value, long? excludeId = null, CancellationToken ct = default)
            => Task.FromResult(Items.Any(item =>
                item.RuleId != excludeId && (item.Term == value || item.Alias == value)));

        public Task AddAsync(SysSensitiveTermRule entity, CancellationToken ct = default)
        {
            Items.Add(entity);
            return Task.CompletedTask;
        }

        public Task<bool> UpdateAsync(SysSensitiveTermRule entity, CancellationToken ct = default)
        {
            UpdateCalls++;
            return Task.FromResult(UpdateResult);
        }
    }
}
