using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 单据编号计数器仓储端口。取号是"读当前值 → 算下一值 → CAS 写回"的乐观并发循环，
/// 不用行锁：跨库（MySQL/PG/SQLServer/Oracle/SQLite）语义一致，冲突时由调用方重试。
/// </summary>
public interface ISysBillRuleSequenceRepository
{
    /// <summary>读取当前计数状态（不发号，不阻塞）</summary>
    Task<SysBillRuleSequence?> GetAsync(long ruleId, CancellationToken ct = default);

    /// <summary>
    /// CAS 推进：仅当 (current_value, current_period) 仍是读取时的值才写入
    /// (next_value, next_period)；返回 1 表示成功，0 表示被并发修改需重读重试。
    /// </summary>
    Task<int> TryAdvanceAsync(long ruleId, long expectedValue, string expectedPeriod,
        long nextValue, string nextPeriod, CancellationToken ct = default);

    /// <summary>重置为指定值（管理端重置流水；同时写回周期键）</summary>
    Task<int> ResetAsync(long ruleId, long value, string period, CancellationToken ct = default);

    /// <summary>新增计数器（与规则同事务）</summary>
    Task AddAsync(SysBillRuleSequence entity, CancellationToken ct = default);

    /// <summary>按规则批量物理删除（随规则删除）</summary>
    Task<int> DeleteByRuleIdsAsync(IReadOnlyCollection<long> ruleIds, CancellationToken ct = default);
}
