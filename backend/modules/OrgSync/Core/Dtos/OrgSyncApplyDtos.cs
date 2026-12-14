namespace MudAdmin.Modules.OrgSync.Dtos;

/// <summary>
/// 绑定回写项：执行侧把本次写入结果固化到 org_sync_binding。
/// 已存在绑定的（source + external_type + external_id）直接更新；Fingerprint 相同即视为无变化（幂等判据）。
/// </summary>
public sealed record OrgSyncBindingWrite(
    string ExternalType,
    string ExternalId,
    string? UnionId,
    long LocalId,
    string? Fingerprint);

/// <summary>用户外部标识（执行侧回写绑定与社交身份用，不参与业务写入）。</summary>
public sealed record OrgSyncUserExternalRef(string ExternalUserId, string? UnionId, string? NickName,
    string? Email, string? AvatarUrl);

/// <summary>停用项：部门或用户的本地 id 与显示名。</summary>
public sealed record OrgSyncDisableItem(long LocalId, string Name, bool IsUser);
