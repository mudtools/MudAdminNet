using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Ports;

/// <summary>
/// 集成子系统仓储端口（触发器 / 执行记录 / 连接器）。
/// 触发器与连接器为配置型聚合（逻辑删除 + 编码唯一），执行记录为追加型轨迹（幂等键唯一）。
/// </summary>
public interface IWorkflowIntegrationRepository
{
    // ---------------- 触发器 ----------------

    /// <summary>按主键加载触发器（逻辑删除行由全局过滤器排除）</summary>
    Task<FlowTrigger?> GetTriggerAsync(long id, CancellationToken ct = default);

    /// <summary>按编码加载触发器（Webhook 回调路径与自动化引用共用）</summary>
    Task<FlowTrigger?> GetTriggerByCodeAsync(string code, CancellationToken ct = default);

    /// <summary>触发器编码是否已存在（排除指定 id）</summary>
    Task<bool> ExistsTriggerCodeAsync(string code, long? excludeId = null, CancellationToken ct = default);

    /// <summary>列出订阅指定事件名的启用触发器（event_key 为空视为通配）</summary>
    Task<IReadOnlyList<FlowTrigger>> ListEnabledEventTriggersAsync(string eventName, CancellationToken ct = default);

    /// <summary>列出到期或未计算下次触发时间的启用定时触发器（多实例各取各的，抢占由 <see cref="AdvanceTimerAsync"/> 收敛）</summary>
    Task<IReadOnlyList<FlowTrigger>> ListDueTimerTriggersAsync(DateTime nowUtc, int limit, CancellationToken ct = default);

    /// <summary>CAS 推进定时触发器的下次触发时间；返回 false 表示已被其他实例抢占</summary>
    Task<bool> AdvanceTimerAsync(long id, DateTime? expectedNextFireAt, DateTime nextFireAt, CancellationToken ct = default);

    /// <summary>新增触发器（同时物理清理同编码墓碑行，避免唯一索引冲突）</summary>
    Task AddTriggerAsync(FlowTrigger entity, CancellationToken ct = default);

    /// <summary>更新触发器配置（0 行受影响表示目标行已不存在）</summary>
    Task<bool> UpdateTriggerAsync(FlowTrigger entity, CancellationToken ct = default);

    /// <summary>批量逻辑删除触发器</summary>
    Task<int> DeleteTriggersAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default);

    // ---------------- 执行记录 ----------------

    /// <summary>按幂等键查找执行记录（重放/重复触发收敛）</summary>
    Task<FlowTriggerRecord?> FindRecordAsync(long triggerId, string dedupeKey, CancellationToken ct = default);

    /// <summary>按主键加载执行记录</summary>
    Task<FlowTriggerRecord?> GetRecordAsync(long id, CancellationToken ct = default);

    /// <summary>
    /// 尝试写入执行记录：命中 (trigger_id, dedupe_key) 唯一索引时返回 false 并给出已存在记录，
    /// 用于 Webhook 重放、事件重复观察与并发请求的幂等收敛。
    /// </summary>
    Task<(bool Inserted, FlowTriggerRecord? Existing)> TryAddRecordAsync(FlowTriggerRecord record,
        CancellationToken ct = default);

    /// <summary>更新执行记录状态（发起结果 / 重试信息）</summary>
    Task<bool> UpdateRecordAsync(FlowTriggerRecord record, CancellationToken ct = default);

    /// <summary>列出到期待重试的执行记录</summary>
    Task<IReadOnlyList<FlowTriggerRecord>> ListDueRetryRecordsAsync(DateTime nowUtc, int limit,
        CancellationToken ct = default);

    // ---------------- 连接器 ----------------

    /// <summary>按主键加载连接器</summary>
    Task<FlowConnector?> GetConnectorAsync(long id, CancellationToken ct = default);

    /// <summary>按编码加载连接器（自动化动作按编码引用）</summary>
    Task<FlowConnector?> GetConnectorByCodeAsync(string code, CancellationToken ct = default);

    /// <summary>连接器编码是否已存在（排除指定 id）</summary>
    Task<bool> ExistsConnectorCodeAsync(string code, long? excludeId = null, CancellationToken ct = default);

    /// <summary>新增连接器（同时物理清理同编码墓碑行）</summary>
    Task AddConnectorAsync(FlowConnector entity, CancellationToken ct = default);

    /// <summary>更新连接器配置（0 行受影响表示目标行已不存在）</summary>
    Task<bool> UpdateConnectorAsync(FlowConnector entity, CancellationToken ct = default);

    /// <summary>批量逻辑删除连接器</summary>
    Task<int> DeleteConnectorsAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default);
}
