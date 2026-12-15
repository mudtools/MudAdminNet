using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// AI 额度绑定仓储端口（sys_ai_quota_assignment；关系表语义，解绑即物理删除）。
/// 「主体 + 模型」唯一性与策略引用关系由用例在事务内校验。
/// </summary>
public interface ISysAiQuotaAssignmentRepository
{
    /// <summary>按主键加载</summary>
    Task<SysAiQuotaAssignment?> GetAsync(long id, CancellationToken ct = default);

    /// <summary>同一「主体 + 模型」组合是否已存在（排除 excludeId，用于唯一性校验）</summary>
    Task<bool> ExistsAsync(string subjectType, long subjectId, string modelKey, long? excludeId = null,
        CancellationToken ct = default);

    /// <summary>批量查已存在的绑定（subjectId → 绑定），供批量绑定按冲突策略跳过或覆盖</summary>
    Task<IReadOnlyDictionary<long, SysAiQuotaAssignment>> FindExistingAsync(string subjectType,
        IReadOnlyCollection<long> subjectIds, string modelKey, CancellationToken ct = default);

    /// <summary>新增绑定（雪花主键由持久化 AOP 回填）</summary>
    Task AddAsync(SysAiQuotaAssignment entity, CancellationToken ct = default);

    /// <summary>批量新增绑定（一次往返；调用方需先排除冲突组合）</summary>
    Task AddRangeAsync(IReadOnlyCollection<SysAiQuotaAssignment> entities, CancellationToken ct = default);

    /// <summary>修改绑定（仅换策略；0 行受影响表示目标不存在）</summary>
    Task<bool> UpdateAsync(SysAiQuotaAssignment entity, CancellationToken ct = default);

    /// <summary>批量物理删除（解绑）</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default);

    /// <summary>按策略统计绑定引用数（policyId → 引用数；策略删除保护）</summary>
    Task<IReadOnlyDictionary<long, int>> CountByPolicyIdsAsync(IReadOnlyCollection<long> policyIds,
        CancellationToken ct = default);
}
