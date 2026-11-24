using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 单据编号规则仓储端口（聚合语义：加载/保存/唯一性判定/批量逻辑删除）。
/// 规则不叠加数据权限：编号规则是全平台共享字典，可见性由菜单/按钮权限控制。
/// </summary>
public interface ISysBillRuleRepository
{
    /// <summary>按主键加载（未删除）</summary>
    Task<SysBillRule?> GetAsync(long id, CancellationToken ct = default);

    /// <summary>按主键批量加载（未删除）</summary>
    Task<IReadOnlyList<SysBillRule>> GetByIdsAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default);

    /// <summary>按规则编码加载（调用方负责归一为大写）</summary>
    Task<SysBillRule?> GetByCodeAsync(string ruleCode, CancellationToken ct = default);

    /// <summary>规则编码是否已存在（excludeId 用于修改场景排除自身）</summary>
    Task<bool> ExistsByCodeAsync(string ruleCode, long? excludeId = null, CancellationToken ct = default);

    /// <summary>物理删除同编码墓碑行（唯一索引 uk_sys_bill_rule_code_del_flag 的插入前清理）</summary>
    Task<int> PurgeDeletedAsync(string ruleCode, CancellationToken ct = default);

    /// <summary>是否有已发布的在线表单引用了该规则编码（删除/改编码前置校验）</summary>
    Task<bool> IsReferencedByPublishedFormAsync(string ruleCode, CancellationToken ct = default);

    /// <summary>新增规则</summary>
    Task AddAsync(SysBillRule entity, CancellationToken ct = default);

    /// <summary>修改规则（0 行受影响表示版本冲突或行已删除）</summary>
    Task<bool> UpdateAsync(SysBillRule entity, CancellationToken ct = default);

    /// <summary>批量逻辑删除</summary>
    Task<int> DeleteAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default);
}
