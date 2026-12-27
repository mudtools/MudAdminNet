using System.ComponentModel.DataAnnotations;
using System.Diagnostics.Metrics;
using System.Net;
using System.Text;
using System.Text.Json;

using Mediator;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Events;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Filters;
using MudAdmin.Api.Middleware;
using MudAdmin.Api.OperLog;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Options;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.IntegrationTests.Web;

/// <summary>
/// 操作日志真实 MVC 管道测试（docs/需求说明-01-系统基础设施.md）：
/// 业务异常经 GlobalExceptionFilter 转 HTTP 200 + R 错误体后，Items 标记交接 OperLogMiddleware，
/// 日志成败以标记为准（状态码不再可信）；NotRoleException 归一 403。
/// 采集面用真实 EndpointMetadata 验证：类级标注不会让 GET 查询被记录，动作级标注的 GET 照常记录（手工元数据集合测不出该缺陷）。
/// </summary>
[Trait("Category", "Component")]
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

    private static async Task<(HttpResponseMessage Response, FakePublisher Publisher)> SendAsync(string method,
        string path, LoginUser? user = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        var publisher = new FakePublisher();
        builder.Services.AddSingleton<IPublisher>(publisher);
        builder.Services.AddSingleton<IOperLogDispatcher>(new TestOperLogDispatcher(publisher));
        builder.Services.AddSingleton<ICurrentUser>(new FakeCurrentUser(user ?? new LoginUser { UserId = 1, Username = "admin" }));
        builder.Services.AddSingleton<IClientInfo>(new FakeClientInfo("10.0.0.1", "Edge", "Windows"));
        builder.Services.AddSingleton(TimeProvider.System);
        // 本测试聚焦查询日志的采集内容，显式打开 RecordQueries（生产默认关闭，见 OperLogOptions）
        builder.Services.Configure<OperLogOptions>(options => options.RecordQueries = true);
        builder.Services.AddControllers(options =>
            {
                options.Filters.Add<GlobalExceptionFilter>();
                options.Filters.Add<PermissionAuthorizationFilter>();
                options.Filters.Add<OperLogOutcomeResultFilter>();
            })
            .AddApplicationPart(typeof(OperLogPipelineTests).Assembly);

        var app = builder.Build();
        app.UseMiddleware<OperLogMiddleware>();
        app.MapControllers();
        await app.StartAsync();

        var client = app.GetTestClient();
        var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (request.Method != HttpMethod.Get)
        {
            request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        }

        var response = await client.SendAsync(request);
        await app.StopAsync();
        return (response, publisher);
    }

    private static Task<(HttpResponseMessage Response, FakePublisher Publisher)> PostAsync(string path,
        LoginUser? user = null)
        => SendAsync("POST", path, user);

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

    [Fact]
    public async Task 控制器直返RFail应记失败并带原消息()
    {
        var (response, publisher) = await PostAsync("/operlog-pipeline/direct-fail");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        Assert.Equal(500, doc.RootElement.GetProperty("code").GetInt32());

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal(1, evt.Status);
        Assert.Equal("调度任务缺少必填参数", evt.ErrorMsg);
    }

    [Fact]
    public async Task 控制器直返RWarn应记失败()
    {
        var (response, publisher) = await PostAsync("/operlog-pipeline/warn");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal(1, evt.Status);
        Assert.Equal("数据已过期，请刷新后重试", evt.ErrorMsg);
    }

    [Fact]
    public async Task 模型校验失败应记失败并带校验摘要()
    {
        var (response, publisher) = await PostAsync("/operlog-pipeline/validation-fail");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal(1, evt.Status);
        Assert.Contains("标题不能为空", evt.ErrorMsg);
    }

    [Fact]
    public async Task 不保存响应体时直返失败仍记失败()
    {
        var (response, publisher) = await PostAsync("/operlog-pipeline/direct-fail-no-body");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal(1, evt.Status);
        Assert.Equal("状态已变更，请刷新后重试", evt.ErrorMsg);
        Assert.Null(evt.JsonResult);
    }

    [Fact]
    public async Task 类级标注的查询请求不应产生操作日志()
    {
        var (response, publisher) = await SendAsync("GET", "/operlog-class/q");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(publisher.Events);
    }

    [Fact]
    public async Task 动作级标注的查询请求应记录并采集查询串()
    {
        var (response, publisher) = await SendAsync("GET", "/operlog-class/q-explicit?id=7&keyword=abc");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal((int)BusinessType.Query, evt.BusinessType);
        Assert.Equal("查询明细", evt.Action);
        Assert.Equal("数据", evt.TargetType);
        Assert.Equal("7", evt.TargetId);
        Assert.Contains("keyword=abc", evt.OperParam);
        Assert.Contains("abc", evt.JsonResult);
    }

    [Fact]
    public async Task 类级标注的写操作应记录并按方法推断类型()
    {
        var (response, publisher) = await SendAsync("POST", "/operlog-class/write");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal((int)BusinessType.Insert, evt.BusinessType);
        Assert.Equal("类级模块", evt.Title);
    }

    [Fact]
    public async Task 动作级声明优先并带回动作与目标对象()
    {
        var (response, publisher) = await SendAsync("POST", "/operlog-class/explicit?id=5");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal((int)BusinessType.Import, evt.BusinessType);
        Assert.Equal("导入数据", evt.Action);
        Assert.Equal("数据", evt.TargetType);
        Assert.Equal("5", evt.TargetId);
        Assert.Equal("类级模块", evt.Title);
    }

    [Fact]
    public async Task 二进制导出端点应记录动作但不采集响应体()
    {
        var (response, publisher) = await SendAsync("POST", "/operlog-class/export");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal((int)BusinessType.Export, evt.BusinessType);
        Assert.Equal("导出数据", evt.Action);
        Assert.Null(evt.JsonResult);
    }

    [Fact]
    public async Task 清空操作自身应留痕()
    {
        var (response, publisher) = await SendAsync("POST", "/operlog-class/clean");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal((int)BusinessType.Clean, evt.BusinessType);
        Assert.Equal("清空数据", evt.Action);
    }

    [Fact]
    public async Task 类级兜底应计入推断指标()
    {
        long inferred = 0;
        using var listener = new MeterListener();
        listener.InstrumentPublished = static (instrument, target) =>
        {
            if (instrument.Meter.Name == OperLogMetrics.MeterName
                && instrument.Name == "mudadmin.operlog.inferred")
            {
                target.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, measurement, _, _) =>
            Interlocked.Add(ref inferred, measurement));
        listener.Start();

        var (_, publisher) = await SendAsync("POST", "/operlog-class/write");

        Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.True(Volatile.Read(ref inferred) >= 1, "走推断兜底的写操作未计入 mudadmin.operlog.inferred");
    }

    [Fact]
    public async Task 追踪ID格式应有效()
    {
        var (_, publisher) = await SendAsync("POST", "/operlog-class/write");

        // 未启用 OTel/Serilog 埋点时 Activity.Current 可能为空（不生成 UUID 替代）；
        // 有值时必须是 32 位 W3C trace-id，便于与 api 日志的 TraceId 直接对查。
        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.True(evt.TraceId is null || evt.TraceId.Length == 32, $"trace id 格式非法：{evt.TraceId}");
    }
}

/// <summary>MVC 失败动作契约：动作必须保持实例方法，供端点发现与激活使用。</summary>
public interface IOperLogFailureActions
{
    IActionResult ServiceFail();

    IActionResult RoleFail();
}

/// <summary>管道测试专用控制器（无构造依赖，不影响其它宿主的 DI 冒烟）。</summary>
[ApiController]
[Route("operlog-pipeline")]
public sealed class OperLogPipelineController : ControllerBase, IOperLogFailureActions
{
    [HttpPost("service-fail")]
    [OperLog("管道测试", BusinessType.Insert, Action = "业务失败")]
    public IActionResult ServiceFail() => throw new ServiceException("业务校验失败");

    [HttpPost("role-fail")]
    [OperLog("管道测试", BusinessType.Insert, Action = "角色失败")]
    public IActionResult RoleFail() => throw new NotRoleException("缺少角色");

    [HttpPost("ok")]
    [OperLog("管道测试", BusinessType.Insert, Action = "成功")]
    public IActionResult Success() => Content("{\"code\":200,\"msg\":\"操作成功\"}", "application/json");

    [HttpPost("perm-fail")]
    [OperLog("管道测试", BusinessType.Insert, Action = "无权限")]
    [RequirePermission("test:perm")]
    public IActionResult PermFail() => Content("{\"code\":200}", "application/json");

    [HttpPost("direct-fail")]
    [OperLog("管道测试", BusinessType.Insert, Action = "直返失败")]
    public IActionResult DirectFail() => new ObjectResult(R.Fail("调度任务缺少必填参数")) { StatusCode = 200 };

    [HttpPost("direct-fail-no-body")]
    [OperLog("管道测试", BusinessType.Insert, Action = "不保存响应失败", IsSaveResponseData = false)]
    public IActionResult DirectFailNoBody() => new ObjectResult(R.Fail("状态已变更，请刷新后重试")) { StatusCode = 200 };

    [HttpPost("warn")]
    [OperLog("管道测试", BusinessType.Insert, Action = "警告")]
    public IActionResult Warn() => new ObjectResult(R.Warn<object?>("数据已过期，请刷新后重试")) { StatusCode = 200 };

    [HttpPost("validation-fail")]
    [OperLog("管道测试", BusinessType.Insert, Action = "校验失败")]
    public IActionResult ValidationFail([FromBody] OperLogValidationBody body) => Ok(body);
}

/// <summary>模型校验测试请求体</summary>
public sealed class OperLogValidationBody
{
    [Required(ErrorMessage = "标题不能为空")]
    public string? Title { get; set; }
}

/// <summary>类级标注控制器：验证 GET 不被记录、写操作回落推断、动作级覆盖类级。</summary>
[ApiController]
[Route("operlog-class")]
[OperLog("类级模块")]
public sealed class ClassLevelOperLogController : ControllerBase
{
    [HttpGet("q")]
    public IActionResult Query() => Content("{\"code\":200}", "application/json");

    [HttpGet("q-explicit")]
    [OperLog("类级模块", BusinessType.Query, Action = "查询明细", Target = "数据", TargetRouteKey = "id")]
    public IActionResult QueryExplicit()
        => Content("{\"code\":200,\"keyword\":\"abc\"}", "application/json");

    [HttpPost("write")]
    public IActionResult Write() => Content("{\"code\":200}", "application/json");

    [HttpPost("explicit")]
    [OperLog("类级模块", BusinessType.Import, Action = "导入数据", Target = "数据", TargetRouteKey = "id")]
    public IActionResult Explicit([FromQuery] int id) => Content("{\"code\":200}", "application/json");

    [HttpPost("export")]
    [OperLog("类级模块", BusinessType.Export, Action = "导出数据", IsSaveResponseData = false)]
    public IActionResult Export()
        => File(new byte[] { 0x50, 0x4B, 0x03, 0x04 },
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "export.xlsx");

    [HttpPost("clean")]
    [OperLog("类级模块", BusinessType.Clean, Action = "清空数据")]
    public IActionResult Clean() => Content("{\"code\":200}", "application/json");
}
