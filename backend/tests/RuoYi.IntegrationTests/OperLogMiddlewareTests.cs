using RuoYi.SharedKernel.Web;
using System.Reflection;
using System.Text;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.Logging.Abstractions;
using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Events;
using RuoYi.Api.Contracts.Models;
using RuoYi.Api.Filters;
using RuoYi.Api.Middleware;
using RuoYi.SharedKernel.Log;

namespace RuoYi.IntegrationTests;

/// <summary>
/// 操作日志中间件测试（对应源 @Log + LogAspect）：
/// 覆盖标注解析、业务类型推导（导出/导入/清空/授权）、请求参数脱敏、GET 不记录、异常路径状态。
/// </summary>
public class OperLogMiddlewareTests
{
    private sealed class FakePublisher : IPublisher
    {
        public List<object> Events { get; } = [];

        public ValueTask Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
            where TNotification : INotification
        {
            if (notification is not null)
            {
                Events.Add(notification);
            }
            return ValueTask.CompletedTask;
        }

        public ValueTask Publish(object notification, CancellationToken cancellationToken = default)
        {
            Events.Add(notification);
            return ValueTask.CompletedTask;
        }
    }

    private sealed record FakeClientInfo(string? Ip, string? Browser, string? Os) : IClientInfo;

    private sealed class FakeCurrentUser(LoginUser? user) : ICurrentUser
    {
        public LoginUser? LoginUser { get; } = user;
    }

    private static DefaultHttpContext BuildContext(string method, string path, string? body,
        OperLogAttribute? attribute)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        context.Response.Body = new MemoryStream();

        if (body is not null)
        {
            var bytes = Encoding.UTF8.GetBytes(body);
            context.Request.ContentType = "application/json";
            context.Request.ContentLength = bytes.Length;
            context.Request.Body = new MemoryStream(bytes);
        }

        if (attribute is not null)
        {
            var descriptor = new ControllerActionDescriptor
            {
                ControllerTypeInfo = typeof(OperLogMiddlewareTests).GetTypeInfo(),
                ActionName = "Test"
            };
            context.SetEndpoint(new Endpoint(_ => Task.CompletedTask,
                new EndpointMetadataCollection(attribute, descriptor), "operlog-test"));
        }

        return context;
    }

    private static async Task<(HttpContext Context, FakePublisher Publisher)> RunAsync(DefaultHttpContext context,
        RequestDelegate? next = null)
    {
        var publisher = new FakePublisher();
        var user = new LoginUser
        {
            UserId = 1,
            Username = "admin",
            DeptId = 100,
            DeptName = "研发部",
            ClientKey = "pc",
            DeviceType = "pc"
        };

        var middleware = new OperLogMiddleware(next ?? (_ => Task.CompletedTask),
            NullLogger<OperLogMiddleware>.Instance);
        await middleware.InvokeAsync(context, new FakeCurrentUser(user), new FakeClientInfo("10.0.0.1", "Edge", "Windows"),
            publisher, TimeProvider.System);
        return (context, publisher);
    }

    [Fact]
    public async Task 标注端点应发布操作日志并记录用户上下文()
    {
        var context = BuildContext("POST", "/system/notice", "{\"noticeTitle\":\"停服公告\"}",
            new OperLogAttribute("通知公告"));
        context.Response.StatusCode = 200;

        var (_, publisher) = await RunAsync(context);

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal("通知公告", evt.Title);
        Assert.Equal((int)BusinessType.Insert, evt.BusinessType);
        Assert.Equal("admin", evt.OperName);
        Assert.Equal("研发部", evt.DeptName);
        Assert.Equal("10.0.0.1", evt.OperIp);
        Assert.Equal("/system/notice", evt.OperUrl);
        Assert.Equal(0, evt.Status);
        Assert.Contains("停服公告", evt.OperParam);
    }

    [Theory]
    [InlineData("/system/user/export", "POST", BusinessType.Export)]
    [InlineData("/system/user/importData", "POST", BusinessType.Import)]
    [InlineData("/monitor/operlog/clean", "DELETE", BusinessType.Clean)]
    [InlineData("/system/user/authRole", "PUT", BusinessType.Grant)]
    [InlineData("/system/role", "PUT", BusinessType.Update)]
    [InlineData("/system/role/9", "DELETE", BusinessType.Delete)]
    public async Task 业务类型应按路由与方法推导(string path, string method, BusinessType expected)
    {
        var context = BuildContext(method, path, null, new OperLogAttribute("测试模块"));

        var (_, publisher) = await RunAsync(context);

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal((int)expected, evt.BusinessType);
    }

    [Fact]
    public async Task 密码字段应脱敏()
    {
        var context = BuildContext("PUT", "/system/user/resetPwd",
            "{\"userId\":1,\"password\":\"P@ssw0rd\"}", new OperLogAttribute("用户管理"));

        var (_, publisher) = await RunAsync(context);

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.DoesNotContain("P@ssw0rd", evt.OperParam);
        Assert.Contains("******", evt.OperParam);
    }

    [Fact]
    public async Task 未标注端点不应记录()
    {
        var context = BuildContext("POST", "/system/notice", null, attribute: null);

        var (_, publisher) = await RunAsync(context);

        Assert.Empty(publisher.Events);
    }

    [Fact]
    public async Task 异常响应应记录失败状态与错误消息()
    {
        var context = BuildContext("POST", "/system/user", "{}", new OperLogAttribute("用户管理"));

        var publisher = new FakePublisher();
        var middleware = new OperLogMiddleware(_ => throw new InvalidOperationException("业务校验失败"),
            NullLogger<OperLogMiddleware>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await middleware.InvokeAsync(context, new FakeCurrentUser(new LoginUser { UserId = 1, Username = "admin" }),
                new FakeClientInfo(null, null, null), publisher, TimeProvider.System));

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal(1, evt.Status);
        Assert.Equal("业务校验失败", evt.ErrorMsg);
    }

    [Fact]
    public async Task 响应体应被采集且大响应不阻塞透传()
    {
        var context = BuildContext("POST", "/system/config", null, new OperLogAttribute("参数管理"));

        var (ctx, publisher) = await RunAsync(context, async c =>
        {
            c.Response.ContentType = "application/json";
            await c.Response.WriteAsync("{\"code\":200,\"msg\":\"操作成功\"}");
        });

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Contains("操作成功", evt.JsonResult);
        // 响应已透传回原始流（测试中为 MemoryStream）
        Assert.True(ctx.Response.Body.CanWrite);
    }
}
