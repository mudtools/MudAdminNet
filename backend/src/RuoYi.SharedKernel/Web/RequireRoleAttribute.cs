namespace RuoYi.SharedKernel.Web;

/// <summary>
/// 角色校验标记（对应源 @SaCheckRole）。
/// Controller/Action 均可标注；由宿主 PermissionAuthorizationFilter 执行。
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class RequireRoleAttribute(params string[] roles) : Attribute
{
    /// <summary>所需角色 roleKey</summary>
    public string[] Roles { get; } = roles;
}