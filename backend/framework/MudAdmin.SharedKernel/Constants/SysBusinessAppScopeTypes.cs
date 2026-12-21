namespace MudAdmin.SharedKernel.Constants;

/// <summary>业务应用可见范围类型常量（sys_business_app_scope.scope_type；All 的 ScopeId 固定为 0）。</summary>
public static class SysBusinessAppScopeTypes
{
    /// <summary>全部用户</summary>
    public const string All = "All";

    /// <summary>按角色</summary>
    public const string Role = "Role";

    /// <summary>按部门</summary>
    public const string Dept = "Dept";

    /// <summary>按用户</summary>
    public const string User = "User";
}
