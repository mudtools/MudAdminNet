namespace MudAdmin.SharedKernel.Security;

/// <summary>
/// 权限校验常量（对应源 @SaCheckPermission / LoginHelper）。
/// </summary>
public static class PermissionConstants
{
    /// <summary>超级管理员角色标识（源 RoleConstants.SUPER_ADMIN）</summary>
    public const string SuperAdmin = "superadmin";

    /// <summary>全部权限通配符（源 ALL_PERMISSION）</summary>
    public const string AllPermission = "*:*:*";
}