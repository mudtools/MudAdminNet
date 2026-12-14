using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Api.Contracts.OrgSync;

/// <summary>
/// 部门写入请求（三方节点 → 本地部门）。
/// LocalDeptId 为空表示新建；ParentDeptId 为本地父部门 id。
/// </summary>
public sealed record OrgDeptUpsert(
    long? LocalDeptId,
    long ParentDeptId,
    string Name,
    int OrderNum,
    long? LeaderUserId,
    string? Phone,
    string? Email,
    bool Enabled);

/// <summary>
/// 用户写入请求（三方节点 → 本地用户）。
/// PrimaryDeptId 必须落在 DeptIds 内（不变量由实现方守卫）。
/// </summary>
public sealed record OrgUserUpsert(
    long? LocalUserId,
    string UserName,
    string NickName,
    string? EmployeeNo,
    string? Email,
    string? PhoneNumber,
    string? Gender,
    string? AvatarUrl,
    long PrimaryDeptId,
    IReadOnlyList<long> DeptIds,
    long? ManagerId,
    bool Enabled,
    IReadOnlyCollection<long>? PostIds);

/// <summary>单个用户的写入结果（失败以 Warnings 表达，不中断整批）。</summary>
public sealed record OrgUserUpsertResult(long UserId, bool Created, IReadOnlyList<string> Warnings);

/// <summary>
/// 组织同步不变量破坏（部门集合为空、主部门不在集合内、部门不存在等）。
/// 批量写入时必须整批回滚，禁止转成单条 Warnings 后继续提交。
/// </summary>
public sealed class OrgSyncInvariantException : ServiceException
{
    public OrgSyncInvariantException(string message) : base(message)
    {
    }
}

/// <summary>
/// 系统组织写入端口（Contracts）：三方同步模块写 sys_dept / sys_user / sys_social 的唯一入口。
/// 由 MudAdmin.Application 实现——模块只允许引用 SharedKernel / Api.Contracts / Infrastructure.Abstractions，
/// 直接引用 Domain 或 Persistence 会被 InfrastructureBoundaryTests 判红。
/// 硬约束：主部门冗余列与关联表在同一事务内一致更新；停用即撤销会话；批量方法批内原子。
/// </summary>
public interface ISystemOrgProvisioner
{
    // 单对象：供登录即时开通（AutoProvisionOnSso）与单条修正使用
    /// <summary>新建或更新单个部门，返回本地部门 id。</summary>
    Task<long> UpsertDeptAsync(OrgDeptUpsert upsert, CancellationToken ct = default);

    /// <summary>迁移单个部门到新父部门。</summary>
    Task MoveDeptAsync(long deptId, long parentDeptId, CancellationToken ct = default);

    /// <summary>启用/停用单个部门。</summary>
    Task SetDeptEnabledAsync(long deptId, bool enabled, CancellationToken ct = default);

    /// <summary>新建或更新单个用户，返回写入结果（含告警）。</summary>
    Task<OrgUserUpsertResult> UpsertUserAsync(OrgUserUpsert upsert, CancellationToken ct = default);

    /// <summary>启用/停用单个用户（停用同时撤销在线会话）。</summary>
    Task SetUserEnabledAsync(long userId, bool enabled, CancellationToken ct = default);

    // 批量：同步主路径。每批一个事务（Executor 按 ChunkSize 切分），批内任一不变量破坏则整批回滚
    /// <summary>批量新建/更新部门，返回本地部门 id（顺序与入参一致）。</summary>
    Task<IReadOnlyList<long>> UpsertDeptsAsync(IReadOnlyCollection<OrgDeptUpsert> upserts,
        CancellationToken ct = default);

    /// <summary>批量迁移部门上级关系。</summary>
    Task MoveDeptsAsync(IReadOnlyCollection<(long DeptId, long ParentDeptId)> moves,
        CancellationToken ct = default);

    /// <summary>批量启用/停用部门。</summary>
    Task SetDeptsEnabledAsync(IReadOnlyCollection<(long DeptId, bool Enabled)> items,
        CancellationToken ct = default);

    /// <summary>批量新建/更新用户，返回各条写入结果（顺序与入参一致）。</summary>
    Task<IReadOnlyList<OrgUserUpsertResult>> UpsertUsersAsync(IReadOnlyCollection<OrgUserUpsert> upserts,
        CancellationToken ct = default);

    /// <summary>批量启用/停用用户（停用同时撤销在线会话）。</summary>
    Task SetUsersEnabledAsync(IReadOnlyCollection<(long UserId, bool Enabled)> items,
        CancellationToken ct = default);

    /// <summary>
    /// 写第三方绑定（source 为带源标识的完整串；externalUserId 与同步 binding.external_id 同源同值）。
    /// </summary>
    Task LinkSocialIdentityAsync(long userId, string source, string externalUserId, string? unionId,
        string? nickName, string? email, string? avatar, CancellationToken ct = default);
}
