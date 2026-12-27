using MudAdmin.SharedKernel.Web;
using System.Text;
using Mediator;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Contracts.Events;
using MudAdmin.Api.Contracts.Models;
using MudAdmin.Api.Filters;
using MudAdmin.Api.Middleware;
using MudAdmin.Api.OperLog;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Log;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.IntegrationTests.Web;

/// <summary>
/// 操作日志中间件测试
/// 覆盖业务类型推导（导出/导入/清空/授权）、请求参数脱敏与敏感字段掩码、响应体内容类型与容量、
/// 动作/目标对象采集、GET 查询串采集、异常路径状态。
/// 类级/动作级解析与「类级标注不覆盖 GET」依赖真实 MVC 端点元数据，由 OperLogPipelineTests 覆盖。
/// </summary>
[Trait("Category", "Component")]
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
            // 非 MVC 端点分支：metadata 只含标记，标记解析走"无 ControllerActionDescriptor"回退。
            // 类级/动作级反射与 GET 不记录由 OperLogPipelineTests 的真实 MVC 管道覆盖。
            context.SetEndpoint(new Endpoint(_ => Task.CompletedTask,
                new EndpointMetadataCollection(attribute), "operlog-test"));
        }

        return context;
    }

    private static readonly LoginUser DefaultUser = new()
    {
        UserId = 1,
        Username = "admin",
        DeptId = 100,
        DeptName = "研发部",
        ClientKey = "mud-admin-2026",
        DeviceType = "pc"
    };

    private static async Task<(HttpContext Context, FakePublisher Publisher)> RunAsync(DefaultHttpContext context,
        RequestDelegate? next = null, OperLogOptions? options = null, LoginUser? user = null, bool anonymous = false)
    {
        var publisher = new FakePublisher();
        var effectiveUser = anonymous ? null : user ?? DefaultUser;

        var middleware = new OperLogMiddleware(next ?? (_ => Task.CompletedTask),
            NullLogger<OperLogMiddleware>.Instance);
        await middleware.InvokeAsync(context, new FakeCurrentUser(effectiveUser), new FakeClientInfo("10.0.0.1", "Edge", "Windows"),
            new TestOperLogDispatcher(publisher), TimeProvider.System, Options.Create(options ?? new OperLogOptions()));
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
    public async Task GET查询参数应采集并脱敏()
    {
        var context = BuildContext("GET", "/system/user/list", null,
            new OperLogAttribute("用户管理", BusinessType.Query) { Action = "查询用户列表", Target = "用户" });
        context.Request.QueryString = new QueryString("?pageNum=1&userName=admin&token=tkn-123");

        var (_, publisher) = await RunAsync(context, options: new OperLogOptions { RecordQueries = true });

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Contains("pageNum=1", evt.OperParam);
        Assert.Contains("userName=admin", evt.OperParam);
        Assert.DoesNotContain("tkn-123", evt.OperParam);
        Assert.Contains("token=******", evt.OperParam);
        Assert.Equal("查询用户列表", evt.Action);
        Assert.Equal((int)BusinessType.Query, evt.BusinessType);
    }

    [Fact]
    public async Task 查询记录关闭时只读请求不落库()
    {
        var context = BuildContext("GET", "/system/user/list", null,
            new OperLogAttribute("用户管理", BusinessType.Query) { Action = "查询用户列表", Target = "用户" });

        var (_, publisher) = await RunAsync(context);

        Assert.Empty(publisher.Events);
    }

    [Fact]
    public async Task 查询记录关闭时写操作仍落库()
    {
        var context = BuildContext("POST", "/system/user", "{\"userName\":\"admin\"}",
            new OperLogAttribute("用户管理", BusinessType.Insert) { Action = "新增用户", Target = "用户" });

        var (_, publisher) = await RunAsync(context);

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal((int)BusinessType.Insert, evt.BusinessType);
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
                new FakeClientInfo(null, null, null), new TestOperLogDispatcher(publisher), TimeProvider.System,
                Options.Create(new OperLogOptions())));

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

    [Fact]
    public async Task 错误标记应优先于状态码判定()
    {
        var context = BuildContext("POST", "/system/user", "{}", new OperLogAttribute("用户管理"));

        // 过滤器把业务异常转成 HTTP 200 + R 错误体，仅留 Items 标记
        var (_, publisher) = await RunAsync(context, c =>
        {
            c.Response.StatusCode = 200;
            c.Items[OperLogConstants.ErrorItemKey] = "没有访问权限";
            return Task.CompletedTask;
        });

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal(1, evt.Status);
        Assert.Equal("没有访问权限", evt.ErrorMsg);
    }

    [Fact]
    public async Task 敏感词守卫拒绝时应丢弃已采集的请求原文()
    {
        var context = BuildContext("POST", "/demo", "{\"projectName\":\"通信工程\"}",
            new OperLogAttribute("测试模块"));

        var (_, publisher) = await RunAsync(context, c =>
        {
            c.Items[SensitiveTermMiddleware.RequestRejectedItemKey] = true;
            c.Items[OperLogConstants.ErrorItemKey] = "请求包含受保护的敏感内容，已拒绝";
            return Task.CompletedTask;
        });

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal(1, evt.Status);
        Assert.Null(evt.OperParam);
        Assert.True(evt.JsonResult is null || !evt.JsonResult.Contains("通信工程", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 错误标记应覆盖4xx状态码的默认消息()
    {
        var context = BuildContext("POST", "/system/user", "{}", new OperLogAttribute("用户管理"));

        var (_, publisher) = await RunAsync(context, c =>
        {
            c.Response.StatusCode = 403;
            c.Items[OperLogConstants.ErrorItemKey] = "没有此角色权限";
            return Task.CompletedTask;
        });

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal(1, evt.Status);
        Assert.Equal("没有此角色权限", evt.ErrorMsg);
    }

    [Fact]
    public async Task 请求参数应按列宽截断()
    {
        var body = "{\"remark\":\"" + new string('x', 2100) + "\"}";
        var context = BuildContext("POST", "/system/notice", body, new OperLogAttribute("通知公告"));

        var (_, publisher) = await RunAsync(context);

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal(2000, evt.OperParam!.Length);
        Assert.EndsWith("...", evt.OperParam);
    }

    [Fact]
    public async Task 错误消息应按列宽截断()
    {
        var context = BuildContext("POST", "/system/user", "{}", new OperLogAttribute("用户管理"));
        var publisher = new FakePublisher();
        var middleware = new OperLogMiddleware(_ => throw new InvalidOperationException(new string('错', 2100)),
            NullLogger<OperLogMiddleware>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await middleware.InvokeAsync(context, new FakeCurrentUser(new LoginUser { UserId = 1, Username = "admin" }),
                new FakeClientInfo(null, null, null), new TestOperLogDispatcher(publisher), TimeProvider.System,
                Options.Create(new OperLogOptions())));

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal(2000, evt.ErrorMsg!.Length);
        Assert.EndsWith("...", evt.ErrorMsg);
    }

    [Fact]
    public async Task 请求路径应按列宽截断()
    {
        var context = BuildContext("POST", "/" + new string('a', 300), null, new OperLogAttribute("测试模块"));

        var (_, publisher) = await RunAsync(context);

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal(255, evt.OperUrl!.Length);
        Assert.EndsWith("...", evt.OperUrl);
    }

    #region 请求体采集边界（docs/需求说明-01-系统基础设施.md L2/L3）

    /// <summary>每次最多返回 1 字节的流，模拟 chunked 分块到达（MemoryStream 直接覆写 ReadAsync(Memory)，故须继承 Stream）</summary>
    private sealed class ChunkedStream(byte[] data) : Stream
    {
        private int _position;
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => data.Length;
        public override long Position { get => _position; set => _position = (int)value; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_position >= data.Length || count == 0)
            {
                return 0;
            }
            buffer[offset] = data[_position++];
            return 1;
        }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_position >= data.Length || buffer.Length == 0)
            {
                return ValueTask.FromResult(0);
            }
            buffer.Span[0] = data[_position++];
            return ValueTask.FromResult(1);
        }
        public override long Seek(long offset, SeekOrigin origin) => _position = origin switch
        {
            SeekOrigin.Begin => (int)offset,
            SeekOrigin.Current => _position + (int)offset,
            _ => data.Length + (int)offset
        };
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task chunked无ContentLength仍应采集请求体()
    {
        var body = "{\"noticeTitle\":\"分块公告\"}";
        var context = BuildContext("POST", "/system/notice", body, new OperLogAttribute("通知公告"));
        context.Request.ContentLength = null; // chunked：无 Content-Length
        context.Request.Body = new ChunkedStream(Encoding.UTF8.GetBytes(body));

        var (_, publisher) = await RunAsync(context);

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Contains("分块公告", evt.OperParam);
    }

    [Fact]
    public async Task ExcludeParamNames应移除命中顶层属性()
    {
        var context = BuildContext("POST", "/system/notice",
            "{\"name\":\"a\",\"secret\":\"s3cr3t\",\"token\":\"t0ken\"}",
            new OperLogAttribute("通知公告") { ExcludeParamNames = "secret, token" });

        var (_, publisher) = await RunAsync(context);

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Contains("name", evt.OperParam);
        Assert.DoesNotContain("s3cr3t", evt.OperParam);
        Assert.DoesNotContain("t0ken", evt.OperParam);
    }

    [Fact]
    public async Task ExcludeParamNames应忽略大小写移除所有命中顶层属性()
    {
        var context = BuildContext("POST", "/ai/mcp-server",
            "{\"name\":\"docs\",\"Headers\":{\"Authorization\":\"first\"},\"HEADERS\":{\"Api-Key\":\"second\"},\"headers\":{\"Token\":\"third\"}}",
            new OperLogAttribute("MCP 服务") { ExcludeParamNames = "headers" });

        var (_, publisher) = await RunAsync(context);

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Contains("name", evt.OperParam);
        Assert.DoesNotContain("first", evt.OperParam);
        Assert.DoesNotContain("second", evt.OperParam);
        Assert.DoesNotContain("third", evt.OperParam);
    }

    [Fact]
    public async Task 非JSON请求体不做排除按原文采集()
    {
        var context = BuildContext("POST", "/system/notice", "name=a&secret=s3cr3t",
            new OperLogAttribute("通知公告") { ExcludeParamNames = "secret" });
        context.Request.ContentType = "application/x-www-form-urlencoded";

        var (_, publisher) = await RunAsync(context);

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.DoesNotContain("s3cr3t", evt.OperParam);
        Assert.Contains("secret=******", evt.OperParam);
    }

    [Fact]
    public async Task 非法JSON配置排除字段时应放弃采集不抛异常()
    {
        var context = BuildContext("POST", "/system/notice", "{invalid json",
            new OperLogAttribute("通知公告") { ExcludeParamNames = "secret" });

        var (_, publisher) = await RunAsync(context);

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Null(evt.OperParam);
    }

    [Fact]
    public async Task JSON请求体被截断且配置排除字段时不得记录敏感原文()
    {
        var body = $"{{\"name\":\"docs\",\"headers\":{{\"Authorization\":\"Bearer {new string('s', 20_000)}\"}}}}";
        var context = BuildContext("POST", "/ai/mcp-server", body,
            new OperLogAttribute("MCP 服务") { ExcludeParamNames = "headers" });

        var (_, publisher) = await RunAsync(context);

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Null(evt.OperParam);
    }

    [Fact]
    public async Task multipart请求体应跳过采集()
    {
        var context = BuildContext("POST", "/system/user/importData", "------boundary\r\ncontent",
            new OperLogAttribute("用户管理"));
        context.Request.ContentType = "multipart/form-data; boundary=----boundary";

        var (_, publisher) = await RunAsync(context);

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Null(evt.OperParam);
    }

    [Fact]
    public async Task 非文本响应不应写入响应体()
    {
        var context = BuildContext("POST", "/system/user/export", null,
            new OperLogAttribute("用户管理", BusinessType.Export));

        var (_, publisher) = await RunAsync(context, async c =>
        {
            c.Response.ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
            await c.Response.Body.WriteAsync(new byte[] { 0x50, 0x4B, 0x03, 0x04 });
        });

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Null(evt.JsonResult);
    }

    [Fact]
    public async Task 敏感字段应集中脱敏()
    {
        var context = BuildContext("POST", "/system/user",
            "{\"userName\":\"admin\",\"token\":\"tkn-123\",\"secret\":\"sec-456\",\"apiKey\":\"key-789\"}",
            new OperLogAttribute("用户管理", BusinessType.Insert));

        var (_, publisher) = await RunAsync(context);

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Contains("admin", evt.OperParam);
        Assert.DoesNotContain("tkn-123", evt.OperParam);
        Assert.DoesNotContain("sec-456", evt.OperParam);
        Assert.DoesNotContain("key-789", evt.OperParam);
        Assert.Contains("******", evt.OperParam);
    }

    [Fact]
    public async Task 动作与目标对象应写入事件()
    {
        var context = BuildContext("PUT", "/system/user/resetPwd", "{}",
            new OperLogAttribute("用户管理", BusinessType.Update)
            {
                Action = "重置密码",
                Target = "用户",
                TargetRouteKey = "userId"
            });
        context.Request.RouteValues = new RouteValueDictionary { ["userId"] = "9" };

        var (_, publisher) = await RunAsync(context);

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal("重置密码", evt.Action);
        Assert.Equal("用户", evt.TargetType);
        Assert.Equal("9", evt.TargetId);
    }

    [Fact]
    public async Task 客户端取消异常应归一为失败并写明中断原因()
    {
        var context = BuildContext("POST", "/system/user", "{}", new OperLogAttribute("用户管理"));
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        context.RequestAborted = cts.Token;
        var publisher = new FakePublisher();
        var middleware = new OperLogMiddleware(c =>
        {
            c.RequestAborted.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }, NullLogger<OperLogMiddleware>.Instance);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await middleware.InvokeAsync(context, new FakeCurrentUser(DefaultUser), new FakeClientInfo(null, null, null),
                new TestOperLogDispatcher(publisher), TimeProvider.System, Options.Create(new OperLogOptions())));

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal(1, evt.Status);
        Assert.Equal(OperLogOutcome.ClientAbortMessage, evt.ErrorMsg);
    }

    [Fact]
    public async Task 响应信封非200应兜底判失败()
    {
        var context = BuildContext("POST", "/system/user", "{}", new OperLogAttribute("用户管理"));

        var (_, publisher) = await RunAsync(context, async c =>
        {
            c.Response.ContentType = "application/json";
            await c.Response.WriteAsync("{\"code\":500,\"msg\":\"业务校验失败\",\"data\":null}");
        });

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal(1, evt.Status);
        Assert.Equal("业务校验失败", evt.ErrorMsg);
    }

    [Fact]
    public async Task 响应信封缺少msg或成功体data内code字段不应误判()
    {
        var context = BuildContext("POST", "/system/user", "{}", new OperLogAttribute("用户管理"));

        var (_, publisher) = await RunAsync(context, async c =>
        {
            c.Response.ContentType = "application/json";
            await c.Response.WriteAsync("{\"code\":200,\"msg\":\"操作成功\",\"data\":{\"code\":500,\"msg\":\"嵌套数据\"}}");
        });

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal(0, evt.Status);
        Assert.Null(evt.ErrorMsg);

        var context2 = BuildContext("POST", "/system/user", "{}", new OperLogAttribute("用户管理"));
        var publisher2 = new FakePublisher();
        var middleware2 = new OperLogMiddleware(async c =>
        {
            c.Response.ContentType = "application/json";
            await c.Response.WriteAsync("{\"code\":500}");
        }, NullLogger<OperLogMiddleware>.Instance);
        await middleware2.InvokeAsync(context2, new FakeCurrentUser(DefaultUser), new FakeClientInfo(null, null, null),
            new TestOperLogDispatcher(publisher2), TimeProvider.System, Options.Create(new OperLogOptions()));
        var evt2 = Assert.IsType<OperLogEvent>(Assert.Single(publisher2.Events));
        Assert.Equal(0, evt2.Status);
    }

    [Theory]
    [InlineData(0, null, null)]
    [InlineData(1, "pc", "mud-admin-2026")]
    [InlineData(2, "app", "mud-biz-2026")]
    [InlineData(2, "xcx", "mud-app-2026")]
    public async Task OperatorType应按登录状态与设备类型取值(int expected, string? deviceType, string? clientKey)
    {
        var context = BuildContext("POST", "/system/user", "{}", new OperLogAttribute("用户管理"));
        if (deviceType is null)
        {
            var (_, publisher) = await RunAsync(context, anonymous: true);
            var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
            Assert.Equal(expected, evt.OperatorType);
            Assert.Null(evt.OperName);
            return;
        }

        var user = new LoginUser { UserId = 2, Username = "u2", ClientKey = clientKey, DeviceType = deviceType };
        var (_, publisher2) = await RunAsync(context, user: user);
        var event2 = Assert.IsType<OperLogEvent>(Assert.Single(publisher2.Events));
        Assert.Equal(expected, event2.OperatorType);
        Assert.Equal(clientKey, event2.ClientKey);
        Assert.Equal(deviceType, event2.DeviceType);
    }

    [Fact]
    public async Task Items中的登录用户应优先于ICurrentUser回落()
    {
        var context = BuildContext("POST", "/system/user", "{}", new OperLogAttribute("用户管理"));
        context.Items[TokenConstants.LoginUserKey] = new LoginUser
        {
            UserId = 99,
            Username = "from-items",
            DeptName = "移动部",
            ClientKey = "mud-app-2026",
            DeviceType = "app"
        };

        var (_, publisher) = await RunAsync(context);

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Equal("from-items", evt.OperName);
        Assert.Equal("mud-app-2026", evt.ClientKey);
        Assert.Equal("app", evt.DeviceType);
        Assert.Equal(2, evt.OperatorType);
    }

    [Fact]
    public async Task 成功响应体应按配置上限截断()
    {
        var context = BuildContext("POST", "/system/config", null,
            new OperLogAttribute("参数管理", BusinessType.Insert));

        var (_, publisher) = await RunAsync(context, async c =>
        {
            c.Response.ContentType = "application/json";
            await c.Response.WriteAsync("{\"code\":200,\"msg\":\"操作成功\",\"data\":\"0123456789\"}");
        }, new OperLogOptions { MaxResultChars = 12 });

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.NotNull(evt.JsonResult);
        Assert.True(evt.JsonResult!.Length <= 12, $"响应体未按配置截断：{evt.JsonResult.Length}");
    }

    [Theory]
    [InlineData("application/json", true)]
    [InlineData("application/json; charset=utf-8", true)]
    [InlineData("application/vnd.api+json", true)]
    [InlineData("text/plain", true)]
    [InlineData("application/xml", true)]
    [InlineData("application/octet-stream", false)]
    [InlineData("image/png", false)]
    public async Task 响应体采集应受内容类型约束(string contentType, bool shouldCapture)
    {
        var context = BuildContext("POST", "/system/config", null,
            new OperLogAttribute("参数管理", BusinessType.Insert));

        var (_, publisher) = await RunAsync(context, async c =>
        {
            c.Response.ContentType = contentType;
            await c.Response.WriteAsync("{\"code\":200,\"msg\":\"操作成功\"}");
        });

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        if (shouldCapture)
        {
            Assert.Contains("操作成功", evt.JsonResult);
        }
        else
        {
            Assert.Null(evt.JsonResult);
        }
    }

    [Fact]
    public async Task 超过缓冲上限的响应体不应落库半截正文()
    {
        var context = BuildContext("POST", "/system/config", null,
            new OperLogAttribute("参数管理", BusinessType.Insert));

        var (_, publisher) = await RunAsync(context, async c =>
        {
            c.Response.ContentType = "application/json";
            // 超过 8192 字节旁路缓冲：半截 JSON 无排障价值，应整体放弃采集
            await c.Response.WriteAsync("{\"data\":\"" + new string('x', 9000) + "\"}");
        });

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Null(evt.JsonResult);
    }

    [Fact]
    public async Task 关闭响应体总开关后一律不采集()
    {
        var context = BuildContext("POST", "/system/config", null,
            new OperLogAttribute("参数管理", BusinessType.Insert));

        var (_, publisher) = await RunAsync(context, async c =>
        {
            c.Response.ContentType = "application/json";
            await c.Response.WriteAsync("{\"code\":200}");
        }, new OperLogOptions { CaptureResponse = false });

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Null(evt.JsonResult);
    }

    [Fact]
    public async Task 数字布尔空值型敏感字段应脱敏()
    {
        var context = BuildContext("POST", "/system/x",
            "{\"userName\":\"admin\",\"apiKey\":123456,\"token\":true,\"secret\":null}",
            new OperLogAttribute("用户管理", BusinessType.Insert));

        var (_, publisher) = await RunAsync(context);

        var evt = Assert.IsType<OperLogEvent>(Assert.Single(publisher.Events));
        Assert.Contains("admin", evt.OperParam);
        Assert.DoesNotContain("123456", evt.OperParam);
        Assert.Contains("******", evt.OperParam);
    }

    #endregion
}
