namespace MudAdmin.Application.AI.Ports;

/// <summary>工具授权条目（工具授权键 × 角色 ID；sys_ai_tool_authorization 的一行）</summary>
public sealed record AiToolGrantEntry(string ToolKey, long RoleId);

/// <summary>单工具授权差集（增量语义：仅作用于 Add/Remove 指定角色）</summary>
public sealed record AiToolGrantDelta(
    string ToolKey,
    IReadOnlyList<long> AddRoleIds,
    IReadOnlyList<long> RemoveRoleIds);

/// <summary>批量差集写入统计（有净变化的工具数、实际新增/移除的授权行数）</summary>
public sealed record AiToolGrantDeltaSummary(
    int ChangedToolCount,
    int AddedCount,
    int RemovedCount);

/// <summary>
/// 工具授权端口：按角色读取授权，默认拒绝。
/// 实现位于 Persistence.FreeSql（<c>AiToolGrantRepository</c>），Ai 适配器只依赖本端口。
/// </summary>
public interface IAiToolGrantProvider
{
    /// <summary>取给定角色集合已获授权的工具授权键（去重；无授权返回空集合）</summary>
    Task<IReadOnlySet<string>> GetGrantedToolKeysAsync(IReadOnlyCollection<long> roleIds,
        CancellationToken ct = default);

    /// <summary>列出全部授权行（管理端按工具授权键聚合展示可见角色）</summary>
    Task<IReadOnlyList<AiToolGrantEntry>> ListAsync(CancellationToken ct = default);

    /// <summary>覆盖式保存某工具的可见角色（先删后插，调用方须在事务内执行）</summary>
    Task ReplaceAsync(string toolKey, IReadOnlyCollection<long> roleIds, CancellationToken ct = default);

    /// <summary>
    /// 差集写入：在调用方事务内读取现有授权并仅写入真实净变化（重复行随删除自愈）。
    /// 实现内所有数据库写操作必须串行执行（同一工作单元不支持并发 SQL）。
    /// </summary>
    Task<AiToolGrantDeltaSummary> ApplyDeltasAsync(IReadOnlyCollection<AiToolGrantDelta> deltas,
        CancellationToken ct = default);
}
