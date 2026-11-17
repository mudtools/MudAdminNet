using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using RuoYi.Api.Contracts.Context;
using RuoYi.SharedKernel.Domain;
using RuoYi.SharedKernel.Security;

namespace RuoYi.Api.Filters;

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
    /// <summary>所需角色 roleKey</summary>
    public string[] Roles { get; } = roles;
}

/// <summary>
/// 权限过滤器（等价源端 @SaCheckPermission 拦截器；未登录由 Authentication 处理，403 由全局异常转换 R 错误体）：
/// 顺序在 [Authorize] 之后，CurrentUser 已由 JwtBearer OnTokenValidated 填充。
/// 属表示层策略：依赖 MVC 元数据，故位于 Api。
/// </summary>
public sealed class PermissionAuthorizationFilter(ICurrentUser currentUser) : IAuthorizationFilter
{
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var loginUser = currentUser.LoginUser;
        if (loginUser is null)
        {
            return; // 匿名/未登录由认证层处理
        }

        // 超管全通：对应源 @SaCheckRole(superadmin) 的 OR 语义与 PermissionChecker 的 superadmin 规则
        if (loginUser.IsSuperAdmin)
        {
            return;
        }

        // 关键：授权过滤器抛出的异常不会被 MVC 异常过滤器处理（官方约束），
        // 因此这里直接返回统一 R 错误结果，绝不 throw，否则 403 会变成 500/开发异常页。
        foreach (var attr in context.ActionDescriptor.EndpointMetadata.OfType<RequirePermissionAttribute>())
        {
            var allowed = attr.Mode == PermissionMode.All
                ? PermissionChecker.HasAllPermissions(loginUser.MenuPermission, attr.Permissions)
                : PermissionChecker.HasAnyPermission(loginUser.MenuPermission, attr.Permissions);
            if (!allowed)
            {
                context.Result = Forbidden(string.Join("|", attr.Permissions));
                return;
            }
        }

        foreach (var attr in context.ActionDescriptor.EndpointMetadata.OfType<RequireRoleAttribute>())
        {
            var roles = loginUser.Roles.Select(r => r.RoleKey);
            if (!PermissionChecker.HasAnyRole(roles, attr.Roles))
            {
                context.Result = Forbidden(string.Join("|", attr.Roles));
                return;
            }
        }
    }

    private static ObjectResult Forbidden(string required)
        => new(R<object?>.Fail(HttpStatus.FORBIDDEN, "没有访问权限"))
        {
            StatusCode = 200, // 与源端一致：HTTP 200 + 业务码
            DeclaredType = typeof(R<object?>)
        };
}
