namespace MudAdmin.Modules.OrgSync.Application.Ports;

/// <summary>同步源连接参数（凭据只从这里读取，不落日志）</summary>
public sealed record OrgSyncProviderConnection(string Source, string DisplayName, string AppId, string AppSecret,
    bool SyncDepts, bool SyncUsers, string? ScopeConfig);

/// <summary>
/// 统一部门节点（Provider 归一化输出）。
/// ExternalDeptId 必填；ParentExternalDeptId 为空表示根节点；LeaderExternalUserId 为主管外部 id。
/// </summary>
public sealed record OrgDeptNode(
    string ExternalDeptId,
    string? ParentExternalDeptId,
    string Name,
    int OrderNum,
    string? LeaderExternalUserId,
    string? Phone,
    string? Email,
    bool Enabled);

/// <summary>
/// 统一用户节点（Provider 归一化输出）。
/// ExternalUserId 必填；UserName 为登录名；DeptExternalIds 非空（至少一个主部门）；
/// PrimaryDeptExternalId 为三方声明的主部门，缺失时按 DeptExternalIds 首项兜底。
/// </summary>
public sealed record OrgUserNode(
    string ExternalUserId,
    string? UnionId,
    string UserName,
    string NickName,
    string? EmployeeNo,
    string? Email,
    string? PhoneNumber,
    string? Gender,
    string? AvatarUrl,
    IReadOnlyList<string> DeptExternalIds,
    string? ManagerExternalUserId,
    bool Enabled,
    bool RemovedInSource,
    string? PrimaryDeptExternalId = null);

/// <summary>单页拉取结果；NextPageToken 为空表示已到末页</summary>
public sealed record OrgSnapshot(
    IReadOnlyList<OrgDeptNode> Depts,
    IReadOnlyList<OrgUserNode> Users,
    string? NextPageToken);

/// <summary>
/// 同步源 Provider 契约（模块内）：三家实现自行映射到统一节点，空外部 id 视为数据错误。
/// </summary>
public interface IOrgSyncProvider
{
    /// <summary>Provider 编码（feishu / wechat / dingtalk）</summary>
    string ProviderCode { get; }

    /// <summary>连通性探针（轻量调用 + token 获取；失败抛 ServiceException）</summary>
    Task ProbeAsync(OrgSyncProviderConnection connection, CancellationToken ct = default);

    /// <summary>
    /// 拉取一页数据。pageToken 为空表示首页；末页返回 NextPageToken=null。
    /// </summary>
    Task<OrgSnapshot> FetchChunkAsync(OrgSyncProviderConnection connection, string? pageToken,
        CancellationToken ct = default);
}
