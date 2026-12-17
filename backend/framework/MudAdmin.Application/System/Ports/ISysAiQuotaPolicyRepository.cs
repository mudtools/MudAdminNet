using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// AI 额度策略仓储端口（sys_ai_quota_policy；物理删除，审计由操作日志承担）。
/// 名称唯一性与「被引用不可删」由用例在事务内校验。
/// </summary>
public interface ISysAiQuotaPolicyRepository
{
    /// <summary>按主键加载</summary>
    Task<SysAiQuotaPolicy?> GetAsync(long id, CancellationToken ct = default);

    /// <summary>策略名称是否已存在（排除 excludeId，用于修改时唯一性校验）</summary>
    Task<bool> ExistsByNameAsync(string name, long? excludeId = null, CancellationToken ct = default);

    /// <summary>新增策略（雪花主键由持久化 AOP 回填）</summary>
    Task AddAsync(SysAiQuotaPolicy entity, CancellationToken ct = default);

    /// <summary>修改策略（0 行受影响表示目标不存在）</summary>
    Task<bool> UpdateAsync(SysAiQuotaPolicy entity, CancellationToken ct = default);

    /// <summary>批量物理删除（调用方需先确认无绑定引用）</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default);
}
