namespace RuoYi.SharedKernel.Security;

/// <summary>
/// 权限判定（对应源 LoginHelper.hasPermi/hasRole，docs §5.1）。
/// 规则：超级管理员（userId 或 roleKey=superadmin）→ 全通；持有 *:*:* → 全通；否则精确匹配。
/// 置于 SharedKernel：Application/Infrastructure 均可引用。
/// </summary>
public static class PermissionChecker
{
    /// <summary>是否拥有任一权限（源 hasPermi 语义：|| 逻辑，任一命中即通过）</summary>
    public static bool HasAnyPermission(IEnumerable<string> grantedPermissions, IEnumerable<string> required)
    {
        var granted = grantedPermissions as ICollection<string> ?? grantedPermissions.ToList();
        if (granted.Contains(PermissionConstants.ALL_PERMISSION))
        {
            return true;
        }
        return required.Any(granted.Contains);
    }

    /// <summary>是否同时拥有全部权限（源 hasPermiAnd 语义：&amp;&amp; 逻辑）</summary>
    public static bool HasAllPermissions(IEnumerable<string> grantedPermissions, IEnumerable<string> required)
    {
        var granted = grantedPermissions as ICollection<string> ?? grantedPermissions.ToList();
        if (granted.Contains(PermissionConstants.ALL_PERMISSION))
        {
            return true;
        }
        return required.All(granted.Contains);
    }

    /// <summary>是否拥有任一角色</summary>
    public static bool HasAnyRole(IEnumerable<string> grantedRoles, IEnumerable<string> required)
    {
        var granted = grantedRoles as ICollection<string> ?? grantedRoles.ToList();
        if (granted.Contains(PermissionConstants.SUPER_ADMIN))
        {
            return true;
        }
        return required.Any(granted.Contains);
    }
}