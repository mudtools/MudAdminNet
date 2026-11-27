namespace MudAdmin.SharedKernel.Web;

/// <summary>
/// 权限校验标记。支持两种形态：
/// <para>  [RequirePermission("system:user:list")]  → 需要任一权限（源 hasPermi）</para>
/// <para>  [RequirePermission("a", "b", Mode = PermissionMode.All)] → 需要全部</para>
/// <para>Controller/Action 均可标注；由宿主 PermissionAuthorizationFilter 执行。</para>
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class RequirePermissionAttribute(params string[] permissions) : Attribute
{

    /// <summary>所需权限码</summary>
    public string[] Permissions { get; } = permissions;

    /// <summary>匹配模式（默认任一）</summary>
    public PermissionMode Mode { get; set; } = PermissionMode.Any;
}