using Microsoft.AspNetCore.Http;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Middleware;
using MudAdmin.SharedKernel.Constants;

namespace MudAdmin.IntegrationTests.Web;

/// <summary>
/// 当前用户作用域中间件回归（docs/需求说明-02-组织机构权限架构.md）：
/// Items 交接的 LoginUser 在请求作用域起点写入 AsyncLocal，下游（含真实异步挂起后）可读，
/// 正常/异常路径结束均清理；匿名请求不写入。
/// </summary>
[Trait("Category", "Component")]
public class CurrentUserScopeMiddlewareTests
{
    [Fact]
    public async Task 下游异步续体应读到当前用户且请求结束后清理()
    {
        LoginUser? seen = null;
        var middleware = new CurrentUserScopeMiddleware(async _ =>
        {
            await Task.Yield(); // 真实挂起后的续体仍须读到环境值（向下流动）
            seen = CurrentUserAmbient.Current;
        });
        var http = new DefaultHttpContext();
        http.Items[TokenConstants.LoginUserKey] = new LoginUser { UserId = 9, Username = "tester" };

        await middleware.InvokeAsync(http);

        Assert.Equal(9, seen?.UserId);
        Assert.Null(CurrentUserAmbient.Current);
    }

    [Fact]
    public async Task 异常路径结束后也应清理()
    {
        var middleware = new CurrentUserScopeMiddleware(_ => throw new InvalidOperationException("boom"));
        var http = new DefaultHttpContext();
        http.Items[TokenConstants.LoginUserKey] = new LoginUser { UserId = 9 };

        await Assert.ThrowsAsync<InvalidOperationException>(() => middleware.InvokeAsync(http));

        Assert.Null(CurrentUserAmbient.Current);
    }

    [Fact]
    public async Task 匿名请求不应写入环境值()
    {
        LoginUser? seen = new();
        var middleware = new CurrentUserScopeMiddleware(_ =>
        {
            seen = CurrentUserAmbient.Current;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(new DefaultHttpContext());

        Assert.Null(seen);
    }
}
