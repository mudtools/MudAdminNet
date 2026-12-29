using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Ports;

/// <summary>
/// 流程定义仓储端口。
/// 覆盖：定义读写、节点与跳转的批量替换（发布不涉及）、发布状态批量更新，
/// 以及"定义是否已被实例/历史任务使用"的占用校验（源 removeDef / unPublish 的前置断言）。
/// </summary>
public interface IFlowDefinitionRepository
{
    /// <summary>按主键加载定义</summary>
    Task<FlowDefinition?> GetAsync(long id, CancellationToken ct = default);

    /// <summary>事务内锁定并加载定义；SQLite 通过写锁兼容行锁语义</summary>
    Task<FlowDefinition?> GetForUpdateAsync(long id, CancellationToken ct = default);

    /// <summary>事务内锁定同一流程编码的全部版本，串行化版本生成与发布切换</summary>
    Task LockFlowCodeAsync(string flowCode, CancellationToken ct = default);

    /// <summary>按主键批量加载定义</summary>
    Task<IReadOnlyList<FlowDefinition>> GetByIdsAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default);

    /// <summary>按流程编码加载全部版本（版本号计算与发布互斥的依据）</summary>
    Task<IReadOnlyList<FlowDefinition>> GetByFlowCodeAsync(string flowCode, CancellationToken ct = default);

    /// <summary>按流程编码加载最新已发布且激活的定义；无可用定义时返回 null</summary>
    Task<FlowDefinition?> GetLatestStartableByFlowCodeAsync(string flowCode, CancellationToken ct = default);

    /// <summary>加载定义的全部节点（按主键升序，即设计器保存顺序）</summary>
    Task<IReadOnlyList<FlowNode>> GetNodesAsync(long definitionId, CancellationToken ct = default);

    /// <summary>加载定义的全部跳转</summary>
    Task<IReadOnlyList<FlowSkip>> GetSkipsAsync(long definitionId, CancellationToken ct = default);

    /// <summary>该定义是否已产生流程实例（源 EXIST_START_TASK 断言）</summary>
    Task<bool> HasInstanceAsync(long definitionId, CancellationToken ct = default);

    /// <summary>各定义已产生的实例数（版本升级向导影响面）</summary>
    Task<IReadOnlyDictionary<long, int>> CountInstancesAsync(IReadOnlyCollection<long> definitionIds,
        CancellationToken ct = default);

    /// <summary>给定定义中已产生流程实例的定义 id 集合（发布时判定"旧版本是否被使用"）</summary>
    Task<IReadOnlyCollection<long>> GetUsedDefinitionIdsAsync(IReadOnlyCollection<long> definitionIds,
        CancellationToken ct = default);

    /// <summary>给定定义中已产生历史任务的定义 id 集合（源 removeDef 的"已被使用不可删除"断言）</summary>
    Task<IReadOnlyCollection<long>> GetHistoryUsedDefinitionIdsAsync(IReadOnlyCollection<long> definitionIds,
        CancellationToken ct = default);

    /// <summary>新增定义（主键由持久化层雪花算法回填）</summary>
    Task AddAsync(FlowDefinition definition, CancellationToken ct = default);

    /// <summary>按实体携带的 DesignRevision 执行 CAS 更新；成功递增 revision，冲突抛并发异常</summary>
    Task<bool> UpdateAsync(FlowDefinition definition, CancellationToken ct = default);

    /// <summary>批量更新发布状态；仅实际发生变化的行递增 DesignRevision</summary>
    Task<int> UpdatePublishStatusAsync(IReadOnlyCollection<long> ids, int publishStatus,
        CancellationToken ct = default);

    /// <summary>批量新增节点</summary>
    Task AddNodesAsync(IReadOnlyList<FlowNode> nodes, CancellationToken ct = default);

    /// <summary>批量新增跳转</summary>
    Task AddSkipsAsync(IReadOnlyList<FlowSkip> skips, CancellationToken ct = default);

    /// <summary>
    /// 设计器保存的差异同步：复用未变行主键，仅更新变化行、插入新增、软删移除。
    /// 与"全删重插"相比保持 flow_node/flow_skip 主键稳定且不累积 del_flag=1 行。
    /// </summary>
    Task SyncGraphAsync(long definitionId, IReadOnlyList<FlowNode> nodes,
        IReadOnlyList<FlowSkip> skips, CancellationToken ct = default);

    /// <summary>批量改写节点表单绑定（定义级默认绑定落在开始节点）</summary>
    Task<int> UpdateNodeFormBindingAsync(IReadOnlyList<FlowNode> nodes, CancellationToken ct = default);

    /// <summary>逻辑删除定义下的全部节点（源 nodeService.remove(defId)）</summary>
    Task<int> DeleteNodesAsync(long definitionId, CancellationToken ct = default);

    /// <summary>逻辑删除定义下的全部跳转（源 skipService.remove(defId)）</summary>
    Task<int> DeleteSkipsAsync(long definitionId, CancellationToken ct = default);

    /// <summary>逻辑删除定义</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default);
}
