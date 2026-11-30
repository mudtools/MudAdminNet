namespace MudAdmin.Application.Ai.Ports;

/// <summary>工具授权条目（工具授权键 × 角色 ID；sys_ai_tool_authorization 的一行）</summary>
public sealed record AiToolGrantEntry(string ToolKey, long RoleId);

/// <summary>
/// 工具授权端口（ADR-13）：按角色读取授权，默认拒绝。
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
}
