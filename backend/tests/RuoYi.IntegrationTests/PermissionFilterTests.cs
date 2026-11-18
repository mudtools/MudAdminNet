using RuoYi.SharedKernel.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Models;
using RuoYi.Api.Filters;
using RuoYi.SharedKernel.Domain;

namespace RuoYi.IntegrationTests;

/// <summary>
/// 权限过滤器契约回归：授权阶段不得抛异常（MVC 异常过滤器不会处理），
/// 必须直接返回 R&lt;object?&gt; 403 结果，否则前端拿到 500/开发异常页。
/// </summary>
public class PermissionFilterTests
{
    private sealed class StubCurrentUser(LoginUser? user) : ICurrentUser
    {
        public LoginUser? LoginUser => user;
    }

    private static AuthorizationFilterContext CreateContext(params object[] metadata)
    {
        var actionDescriptor = new ActionDescriptor { EndpointMetadata = metadata.ToList() };
        return new AuthorizationFilterContext(
            new ActionContext(new DefaultHttpContext(), new RouteData(), actionDescriptor),
            new List<IFilterMetadata>());
    }

    private static LoginUser UserWith(params string[] permissions)
    {
        var user = new LoginUser { UserId = 1, Username = "tester" };
        foreach (var permission in permissions)
        {
            user.MenuPermission.Add(permission);
        }
        return user;
    }

    [Fact]
    public void 缺权限时应返回R403结果而非抛出()
    {
        var filter = new PermissionAuthorizationFilter(new StubCurrentUser(UserWith("system:user:list")));
        var context = CreateContext(new RequirePermissionAttribute("system:role:list"));

        filter.OnAuthorization(context);

        var result = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(200, result.StatusCode); // 与源端一致：HTTP 200 + 业务码
        var body = Assert.IsType<R<object?>>(result.Value);
        Assert.Equal(HttpStatus.FORBIDDEN, body.Code);
    }

    [Fact]
    public void 有任一权限时应放行()
    {
        var filter = new PermissionAuthorizationFilter(new StubCurrentUser(UserWith("system:user:list")));
        var context = CreateContext(new RequirePermissionAttribute("system:user:list", "system:role:list"));

        filter.OnAuthorization(context);

        Assert.Null(context.Result);
    }

    [Fact]
    public void 角色不匹配时应返回R403结果()
    {
        var user = UserWith();
        user.Roles.Add(new RoleDto(1, "普通角色", "common", "1", "0"));
        var filter = new PermissionAuthorizationFilter(new StubCurrentUser(user));
        var context = CreateContext(new RequireRoleAttribute("superadmin"));

        filter.OnAuthorization(context);

        var result = Assert.IsType<ObjectResult>(context.Result);
        Assert.Equal(HttpStatus.FORBIDDEN, Assert.IsType<R<object?>>(result.Value).Code);
    }

    [Fact]
    public void 未登录时交由认证层处理()
    {
        var filter = new PermissionAuthorizationFilter(new StubCurrentUser(null));
        var context = CreateContext(new RequirePermissionAttribute("system:user:list"));

        filter.OnAuthorization(context);

        Assert.Null(context.Result);
    }
}
