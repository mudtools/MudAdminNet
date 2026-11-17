using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using RuoYi.Api.Contracts.Context;
using RuoYi.SharedKernel.Exceptions;
using RuoYi.SharedKernel.Security;

namespace RuoYi.Infrastructure.Identity;

/// <summary>
/// 权限校验标记（对应源 @SaCheckPermission）。支持两种形态：
///   [RequirePermission("system:user:list")]  → 需要任一权限（源 hasPermi）
///   [RequirePermission("a", "b", Mode = PermissionMode.All)] → 需要全部
/// Controller/Action 均可标注；由 <see cref="PermissionAuthorizationFilter"/> 执行。
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class RequirePermissionAttribute : Attribute
{
    public RequirePermissionAttribute(params string[] permissions)
    {
        Permissions = permissions;
    }

    /// <summary>所需权限码</summary>
    public string[] Permissions { get; }

    /// <summary>匹配模式（默认任一）</summary>
    public PermissionMode Mode { get; set; } = PermissionMode.Any;
}

/// <summary>权限匹配模式</summary>
public enum PermissionMode
{
    Any,
    All
}

/// <summary>
/// 角色校验标记（对应源 @SaCheckRole）
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class RequireRoleAttribute(params string[] roles) : Attribute
{
    public string[] Roles { get; } = roles;
}

/// <summary>
/// 权限过滤器（等价源端 @SaCheckPermission 拦截器；未登录由 Authentication 处理，403 由全局异常转换 R 错误体）：
/// 顺序在 [Authorize] 之后，因此 CurrentUserContext 已由 JwtBearer OnTokenValidated 填充。
/// </summary>
public sealed class PermissionAuthorizationFilter : IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var loginUser = CurrentUserContext.LoginUser;
        if (loginUser is null)
        {
            return; // 匿名/未登录由认证层处理
        }

        // 元数据按 Action → Controller 顺序，AllowMultiple 累计
        var attributes = context.ActionDescriptor.EndpointMetadata
            .OfType<RequirePermissionAttribute>()
            .ToList();

        foreach (var attr in attributes)
        {
            var ok = attr.Mode == PermissionMode.All
                ? PermissionChecker.HasAllPermissions(loginUser.MenuPermission, attr.Permissions)
                : PermissionChecker.HasAnyPermission(loginUser.MenuPermission, attr.Permissions);
            if (!ok)
            {
                throw new NotPermissionException(string.Join("|", attr.Permissions));
            }
        }

        foreach (var attr in context.ActionDescriptor.EndpointMetadata.OfType<RequireRoleAttribute>())
        {
            var roles = loginUser.Roles.Select(r => r.RoleKey);
            if (!PermissionChecker.HasAnyRole(roles, attr.Roles))
            {
                throw new NotRoleException(string.Join("|", attr.Roles));
            }
        }
    }
}