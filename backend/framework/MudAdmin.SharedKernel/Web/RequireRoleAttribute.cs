namespace MudAdmin.SharedKernel.Web;

/// <summary>
/// 角色校验标记（对应源 @SaCheckRole）。支持两种形态：
///   [RequireRole("admin")] → 任一角色命中即通过（源 OR 语义）
///   [RequireRole("admin", "audit", Mode = PermissionMode.All)] → 须同时持有全部角色（源 AND 语义）
/// Controller/Action 均可标注；由宿主 PermissionAuthorizationFilter 执行。
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class RequireRoleAttribute(params string[] roles) : Attribute
{
    /// <summary>所需角色 roleKey</summary>
    public string[] Roles { get; } = roles;

    /// <summary>匹配模式（默认任一）</summary>
    public PermissionMode Mode { get; set; } = PermissionMode.Any;
}