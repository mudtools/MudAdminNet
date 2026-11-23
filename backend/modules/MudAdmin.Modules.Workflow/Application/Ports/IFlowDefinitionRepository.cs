using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Ports;

/// <summary>
/// 流程定义仓储端口（对应源 warm-flow DefService / NodeService / SkipService / InsService 的定义侧能力）。
/// 覆盖：定义读写、节点与跳转的批量替换（发布不涉及）、发布状态批量更新，
/// 以及"定义是否已被实例/历史任务使用"的占用校验（源 removeDef / unPublish 的前置断言）。
/// </summary>
public interface IFlowDefinitionRepository
{
    /// <summary>按主键加载定义</summary>
    Task<FlowDefinition?> GetAsync(long id, CancellationToken ct = default);

    /// <summary>按主键批量加载定义</summary>
    Task<IReadOnlyList<FlowDefinition>> GetByIdsAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default);

    /// <summary>按流程编码加载全部版本（版本号计算与发布互斥的依据）</summary>
    Task<IReadOnlyList<FlowDefinition>> GetByFlowCodeAsync(string flowCode, CancellationToken ct = default);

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

    /// <summary>整行更新定义（调用方先合并未提交字段，等价源 MyBatis-Plus updateById 的非空更新语义）</summary>
    Task<bool> UpdateAsync(FlowDefinition definition, CancellationToken ct = default);

    /// <summary>批量更新发布状态（0未发布 1已发布 9已失效）</summary>
    Task<int> UpdatePublishStatusAsync(IReadOnlyCollection<long> ids, int publishStatus,
        CancellationToken ct = default);

    /// <summary>批量新增节点</summary>
    Task AddNodesAsync(IReadOnlyList<FlowNode> nodes, CancellationToken ct = default);

    /// <summary>批量新增跳转</summary>
    Task AddSkipsAsync(IReadOnlyList<FlowSkip> skips, CancellationToken ct = default);

    /// <summary>
    /// 版本升级改绑：把定义及其节点上 <c>form_custom=Y</c> 且 <c>form_path=旧表单id</c> 的绑定改为新表单 id。
    /// 返回受影响行数（定义 + 节点）。
    /// </summary>
    Task<int> RebindFormIdAsync(IReadOnlyCollection<long> definitionIds, string oldFormPath, string newFormPath,
        CancellationToken ct = default);

    /// <summary>逻辑删除定义下的全部节点（源 nodeService.remove(defId)）</summary>
    Task<int> DeleteNodesAsync(long definitionId, CancellationToken ct = default);

    /// <summary>逻辑删除定义下的全部跳转（源 skipService.remove(defId)）</summary>
    Task<int> DeleteSkipsAsync(long definitionId, CancellationToken ct = default);

    /// <summary>逻辑删除定义</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default);
}
