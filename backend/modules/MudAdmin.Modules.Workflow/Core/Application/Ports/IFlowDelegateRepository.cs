using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Ports;

/// <summary>
/// 委托代理仓储：CRUD 与「当前生效委托」查询。
/// 生效映射由引擎在任务创建时消费（委托人 → 代理人，只替换一跳，不再级联）。
/// </summary>
public interface IFlowDelegateRepository
{
    /// <summary>按主键取存活委托</summary>
    Task<FlowDelegation?> GetAsync(long id, CancellationToken ct = default);

    /// <summary>同一委托人是否存在时间窗重叠的启用委托（排除自身）</summary>
    Task<bool> OverlapsAsync(long delegatorId, DateTime startAt, DateTime endAt, long? excludeId = null,
        CancellationToken ct = default);

    /// <summary>在事务内取得委托人的数据库互斥锁；必须在上面的重叠检查之前调用</summary>
    Task AcquireDelegatorLockAsync(long delegatorId, CancellationToken ct = default);

    /// <summary>流程分类是否存在</summary>
    Task<bool> CategoryExistsAsync(long categoryId, CancellationToken ct = default);

    /// <summary>流程定义是否存在</summary>
    Task<bool> DefinitionExistsAsync(long definitionId, CancellationToken ct = default);

    /// <summary>新增</summary>
    Task AddAsync(FlowDelegation entity, CancellationToken ct = default);

    /// <summary>
    /// 按原委托人和更新时间条件更新；管理员可传 null 取消委托人的额外收窄。
    /// 归属或版本在写入前变化时返回 false，由命令事务回滚。
    /// </summary>
    Task<bool> UpdateIfOwnedAsync(FlowDelegation entity, long expectedDelegatorId, long? ownerId,
        CancellationToken ct = default);

    /// <summary>按委托人条件批量逻辑删除；ownerId 为 null 时仅管理员可跨用户。</summary>
    Task<int> DeleteIfOwnedAsync(IReadOnlyCollection<long> ids, long? ownerId, CancellationToken ct = default);

    /// <summary>
    /// 查询给定委托人在当前时刻对目标流程生效的代理映射（委托人 → 代理人）。
    /// 多命中时按范围精确度（DEFINITION &gt; CATEGORY &gt; ALL）与开始时间取一条。
    /// </summary>
    Task<IReadOnlyDictionary<long, long>> GetActiveMappingsAsync(IReadOnlyCollection<long> delegatorIds,
        long definitionId, long? categoryId, DateTime nowUtc, CancellationToken ct = default);
}
