namespace MudAdmin.SharedKernel.Security;

/// <summary>
/// 权限判定（对应源 LoginHelper.hasPermi/hasRole，docs/需求说明-01-系统基础设施.md）。
/// 权限规则：持有 *:*:* → 全通；否则精确匹配。
/// 角色规则：纯集合匹配；超级管理员豁免统一由调用方经 LoginUser.IsSuperAdmin 判定（唯一来源），
/// 本类不再内嵌 superadmin 旁路，避免"持有标识符"与"真实超管"语义漂移。
/// 置于 SharedKernel：Application/Infrastructure 均可引用。
/// </summary>
public static class PermissionChecker
{
    /// <summary>是否拥有任一权限（源 hasPermi 语义：|| 逻辑，任一命中即通过）</summary>
    public static bool HasAnyPermission(IEnumerable<string> grantedPermissions, IEnumerable<string> required)
    {
        var granted = grantedPermissions as ICollection<string> ?? grantedPermissions.ToList();
        if (granted.Contains(PermissionConstants.AllPermission))
        {
            return true;
        }
        return required.Any(granted.Contains);
    }

    /// <summary>是否同时拥有全部权限（源 hasPermiAnd 语义：&amp;&amp; 逻辑）</summary>
    public static bool HasAllPermissions(IEnumerable<string> grantedPermissions, IEnumerable<string> required)
    {
        var granted = grantedPermissions as ICollection<string> ?? grantedPermissions.ToList();
        if (granted.Contains(PermissionConstants.AllPermission))
        {
            return true;
        }
        return required.All(granted.Contains);
    }

    /// <summary>是否拥有任一角色（源 hasRole OR 语义；超管豁免由调用方判定）</summary>
    public static bool HasAnyRole(IEnumerable<string> grantedRoles, IEnumerable<string> required)
    {
        var granted = grantedRoles as ICollection<string> ?? grantedRoles.ToList();
        return required.Any(granted.Contains);
    }

    /// <summary>是否同时拥有全部角色（源 @SaCheckRole(mode=AND) 语义；超管豁免由调用方判定）</summary>
    public static bool HasAllRoles(IEnumerable<string> grantedRoles, IEnumerable<string> required)
    {
        var granted = grantedRoles as ICollection<string> ?? grantedRoles.ToList();
        return required.All(granted.Contains);
    }
}