using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Security;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.Api.Filters;

/// <summary>
/// 权限过滤器（等价源端 @SaCheckPermission 拦截器；未登录由 Authentication 处理，403 由全局异常转换 R 错误体）：
/// 顺序在 [Authorize] 之后，CurrentUser 已由 CurrentUserScopeMiddleware 写入环境值
/// （JwtBearer OnTokenValidated 仅把 LoginUser 交接在 HttpContext.Items，认证事件内写 AsyncLocal 下游读不到）。
/// 属表示层策略：依赖 MVC 元数据，故位于 Api；标记特性（RequirePermission/RequireRole）在 SharedKernel.Web。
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
                context.HttpContext.Items[OperLogConstants.ErrorItemKey] = "没有访问权限";
                context.Result = Forbidden(string.Join("|", attr.Permissions));
                return;
            }
        }

        foreach (var attr in context.ActionDescriptor.EndpointMetadata.OfType<RequireRoleAttribute>())
        {
            var roles = loginUser.Roles.Select(r => r.RoleKey);
            var allowed = attr.Mode == PermissionMode.All
                ? PermissionChecker.HasAllRoles(roles, attr.Roles)
                : PermissionChecker.HasAnyRole(roles, attr.Roles);
            if (!allowed)
            {
                context.HttpContext.Items[OperLogConstants.ErrorItemKey] = "没有访问权限";
                context.Result = Forbidden(string.Join("|", attr.Roles));
                return;
            }
        }
    }

    private static ObjectResult Forbidden(string required)
        => new(R.Fail(HttpStatus.Forbidden, "没有访问权限"))
        {
            StatusCode = 200, // 与源端一致：HTTP 200 + 业务码
            DeclaredType = typeof(R<object?>)
        };
}