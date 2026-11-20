using System.Net;
using System.Text.Json;

using Mediator;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using RuoYi.Api.Contracts.Context;
using RuoYi.Api.Contracts.Events;
using RuoYi.Api.Contracts.Models;
using RuoYi.Api.Filters;
using RuoYi.Api.Middleware;
using RuoYi.SharedKernel.Exceptions;
using RuoYi.SharedKernel.Web;

namespace RuoYi.IntegrationTests;

/// <summary>
/// 操作日志真实 MVC 管道测试（observability-remediation-plan O1，TestServer）：
/// 业务异常经 GlobalExceptionFilter 转 HTTP 200 + R 错误体后，Items 标记交接 OperLogMiddleware，
/// 日志成败以标记为准（状态码不再可信）；NotRoleException 归一 403。
/// </summary>
public class OperLogPipelineTests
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

    private static async Task<(HttpResponseMessage Response, FakePublisher Publisher)> PostAsync(string path,
        LoginUser? user = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        var publisher = new FakePublisher();
        builder.Services.AddSingleton<IPublisher>(publisher);
        builder.Services.AddSingleton<ICurrentUser>(new FakeCurrentUser(user ?? new LoginUser { UserId = 1, Username = "admin" }));
        builder.Services.AddSingleton<IClientInfo>(new FakeClientInfo("10.0.0.1", "Edge", "Windows"));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddControllers(options =>
            {
                options.Filters.Add<GlobalExceptionFilter>();
                options.Filters.Add<PermissionAuthorizationFilter>();
            })
            .AddApplicationPart(typeof(OperLogPipelineTests).Assembly);

        var app = builder.Build();
        app.UseMiddleware<OperLogMiddleware>();
        app.MapControllers();
        await app.StartAsync();

        var client = app.GetTestClient();
        var response = await client.PostAsync(path, new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
        await app.StopAsync();
        return (response, publisher);
    }

    [Fact]
    public async Task 业务异常转200后日志仍应记失败()
    {
        var (response, publisher) = await PostAsync("/operlog-pipeline/service-fail");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        Assert.Equal(500, doc.RootElement.GetProperty("code").GetInt32());

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal(1, evt.Status);
        Assert.Equal("业务校验失败", evt.ErrorMsg);
    }

    [Fact]
    public async Task 角色异常应归一403且日志记失败()
    {
        var (response, publisher) = await PostAsync("/operlog-pipeline/role-fail");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        Assert.Equal(403, doc.RootElement.GetProperty("code").GetInt32());

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal(1, evt.Status);
        Assert.Equal("缺少角色", evt.ErrorMsg);
    }

    [Fact]
    public async Task 成功请求日志应记成功()
    {
        var (response, publisher) = await PostAsync("/operlog-pipeline/ok");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal(0, evt.Status);
        Assert.Null(evt.ErrorMsg);
    }

    [Fact]
    public async Task 授权拒绝转200后日志仍应记失败()
    {
        // 非超管且无目标权限：PermissionAuthorizationFilter 直接返回 R 错误体（不经异常过滤器）
        var user = new LoginUser { UserId = 2, Username = "u", MenuPermission = new HashSet<string>() };
        var (response, publisher) = await PostAsync("/operlog-pipeline/perm-fail", user);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        Assert.Equal(403, doc.RootElement.GetProperty("code").GetInt32());

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal(1, evt.Status);
        Assert.Equal("没有访问权限", evt.ErrorMsg);
    }
}

/// <summary>管道测试专用控制器（无构造依赖，不影响其它宿主的 DI 冒烟）。</summary>
[ApiController]
[Route("operlog-pipeline")]
public sealed class OperLogPipelineController : ControllerBase
{
    [HttpPost("service-fail")]
    [OperLog("管道测试")]
    public IActionResult ServiceFail() => throw new ServiceException("业务校验失败");

    [HttpPost("role-fail")]
    [OperLog("管道测试")]
    public IActionResult RoleFail() => throw new NotRoleException("缺少角色");

    [HttpPost("ok")]
    [OperLog("管道测试")]
    public IActionResult Success() => Content("{\"code\":200,\"msg\":\"操作成功\"}", "application/json");

    [HttpPost("perm-fail")]
    [OperLog("管道测试")]
    [RequirePermission("test:perm")]
    public IActionResult PermFail() => Content("{\"code\":200}", "application/json");
}