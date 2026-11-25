using MudAdmin.Domain.System;

namespace MudAdmin.Application.System.Ports;

/// <summary>
/// 业务敏感词规则仓储端口。规则属系统配置，不叠加部门/创建人数据权限；
/// 访问控制由控制器权限码承担。规则只停用不删除。
/// </summary>
public interface ISysSensitiveTermRuleRepository
{
    /// <summary>按主键加载</summary>
    Task<SysSensitiveTermRule?> GetAsync(long ruleId, CancellationToken ct = default);

    /// <summary>术语是否已存在（excludeId 用于修改场景排除自身）</summary>
    Task<bool> ExistsTermAsync(string term, long? excludeId = null, CancellationToken ct = default);

    /// <summary>别名是否已存在（excludeId 用于修改场景排除自身）</summary>
    Task<bool> ExistsAliasAsync(string aliasValue, long? excludeId = null,
        CancellationToken cancellationToken = default);

    /// <summary>某一列是否已存在该值（术语列或别名列任一命中）</summary>
    Task<bool> ExistsTermOrAliasAsync(string value, long? excludeId = null, CancellationToken ct = default);

    /// <summary>新增规则</summary>
    Task AddAsync(SysSensitiveTermRule entity, CancellationToken ct = default);

    /// <summary>修改规则（0 行受影响表示版本冲突或行不存在）</summary>
    Task<bool> UpdateAsync(SysSensitiveTermRule entity, CancellationToken ct = default);
}
