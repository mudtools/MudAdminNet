using FreeSql;

using MudAdmin.Application.System.Ports;
using MudAdmin.Domain.System;

namespace MudAdmin.Persistence.FreeSql.Persistence.Repositories;

/// <summary>
/// 单据编号计数器仓储实现。取号用 (current_value, current_period) 乐观 CAS：
/// 五方言统一为单条 UPDATE ... WHERE 原值匹配，冲突返回 0 行由调用方重试；
/// 不使用 SELECT ... FOR UPDATE，避免不同数据库锁语义与连接池长事务。
/// </summary>
public sealed class SysBillRuleSequenceRepository(IFreeSql fsql, TimeProvider timeProvider)
    : ISysBillRuleSequenceRepository
{
    public async Task<SysBillRuleSequence?> GetAsync(long ruleId, CancellationToken ct = default)
        => await fsql.Select<SysBillRuleSequence>().Where(a => a.RuleId == ruleId).FirstAsync(ct);

    /// <summary>update_time 即最后发号时间；逐列 Set 不触发审计 AOP，必须显式写入</summary>
    public async Task<int> TryAdvanceAsync(long ruleId, long expectedValue, string expectedPeriod,
        long nextValue, string nextPeriod, CancellationToken ct = default)
        => await fsql.Update<SysBillRuleSequence>()
            .Set(a => a.CurrentValue, nextValue)
            .Set(a => a.CurrentPeriod, nextPeriod)
            .Set(a => a.UpdateTime, timeProvider.GetUtcNow().UtcDateTime)
            .Where(a => a.RuleId == ruleId && a.CurrentValue == expectedValue && a.CurrentPeriod == expectedPeriod)
            .ExecuteAffrowsAsync(ct);

    /// <summary>重置不改变“最后发号时间”语义，因此不写 update_time</summary>
    public async Task<int> ResetAsync(long ruleId, long value, string period, CancellationToken ct = default)
        => await fsql.Update<SysBillRuleSequence>()
            .Set(a => a.CurrentValue, value)
            .Set(a => a.CurrentPeriod, period)
            .Where(a => a.RuleId == ruleId)
            .ExecuteAffrowsAsync(ct);

    public async Task AddAsync(SysBillRuleSequence entity, CancellationToken ct = default)
        => await fsql.Insert(entity).ExecuteAffrowsAsync(ct);

    public async Task<int> DeleteByRuleIdsAsync(IReadOnlyCollection<long> ruleIds, CancellationToken ct = default)
    {
        var idArray = ruleIds as long[] ?? ruleIds.ToArray();
        if (idArray.Length == 0)
        {
            return 0;
        }
        return await fsql.Delete<SysBillRuleSequence>()
            .Where(a => idArray.Contains(a.RuleId))
            .ExecuteAffrowsAsync(ct);
    }
}
