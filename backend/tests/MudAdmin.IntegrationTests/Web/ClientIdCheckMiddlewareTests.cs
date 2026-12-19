using System.Security.Claims;
using System.Text;

using System.Reflection;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using MudAdmin.Api.Controllers.Ai;
using MudAdmin.Api.Controllers.Monitor;
using MudAdmin.Api.Controllers.Push;
using MudAdmin.Api.Controllers.System;
using MudAdmin.Api.Controllers.Workflow;
using MudAdmin.Api.Contracts.Directory;
using MudAdmin.Api.Contracts.Context;
using MudAdmin.Api.Middleware;
using MudAdmin.Api.Pipeline;
using MudAdmin.Domain.System;
using MudAdmin.Install;
using MudAdmin.Seeding;
using MudAdmin.Modules.DocumentLibrary.Controllers;
using MudAdmin.Modules.Workflow.Controllers;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Web;

namespace MudAdmin.IntegrationTests.Web;

/// <summary>
/// clientid 必传语义回归（docs/需求说明-02-组织机构权限架构.md，离线直接驱动）：
/// 核心不变量——已认证请求且 token 含 clientid claim 时，header/Query 均缺失即拒绝
/// ；SSE EventSource 走 Query 传参放行
/// 策略读取失败按 ClientCheck:FailOpen 决定放行/拒绝。
/// </summary>
[Trait("Category", "Component")]
public class ClientIdCheckMiddlewareTests
{
    private sealed class FakeClientInfo(string? ip) : IClientInfo
    {
        public string? Ip { get; } = ip;

        public string? Browser => null;

        public string? Os => null;
    }

    private sealed class FakeClientPolicyReader(ClientPolicy? policy) : IClientPolicyReader
    {
        public Task<ClientPolicy?> GetAsync(string clientId, CancellationToken ct = default)
            => Task.FromResult(policy);
    }

    private sealed class ThrowingPolicyReader : IClientPolicyReader
    {
        public Task<ClientPolicy?> GetAsync(string clientId, CancellationToken ct = default)
            => throw new InvalidOperationException("目录库暂时不可用");
    }

    private static ClientIdCheckMiddleware Build(
        Action? onCalled = null, bool? failOpen = null)
        => new(_ =>
        {
            onCalled?.Invoke();
            return Task.CompletedTask;
        }, NullLogger<ClientIdCheckMiddleware>.Instance,
            Options.Create(new ClientCheckOptions { FailOpen = failOpen ?? new ClientCheckOptions().FailOpen }));

    /// <summary>已认证上下文：token 含 clientid=client-a claim</summary>
    private static DefaultHttpContext AuthedContext()
    {
        var context = new DefaultHttpContext();
        context.Request.Path = "/system/user/list";
        context.Response.Body = new MemoryStream();
        context.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(TokenConstants.ClientIdClaim, "client-a")], "test"));
        return context;
    }

    private static HttpContext WithPolicyReader(HttpContext context, IClientPolicyReader reader)
    {
        context.RequestServices = new ServiceCollection().AddSingleton(reader).BuildServiceProvider();
        return context;
    }

    private static HttpContext WithEndpoint(HttpContext context, Type controller, string actionName)
    {
        var method = controller.GetMethod(actionName, BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)!;
        var descriptor = new ControllerActionDescriptor
        {
            ControllerTypeInfo = controller.GetTypeInfo(),
            MethodInfo = method
        };
        context.SetEndpoint(new RouteEndpoint(_ => Task.CompletedTask,
            RoutePatternFactory.Parse(context.Request.Path.Value!), 0,
            new EndpointMetadataCollection(descriptor), "test"));
        return context;
    }

    private static async Task<string> ReadBodyAsync(HttpContext context)
    {
        context.Response.Body.Position = 0;
        return await new StreamReader(context.Response.Body, Encoding.UTF8).ReadToEndAsync();
    }

    [Fact]
    public async Task 已认证请求缺失clientid应拒绝()
    {
        var called = false;
        var context = AuthedContext();

        await Build(() => called = true).InvokeAsync(
            WithPolicyReader(context, new FakeClientPolicyReader(null)), new FakeClientInfo("10.0.0.1"));

        Assert.False(called);
        Assert.Contains("客户端id不能为空", await ReadBodyAsync(context));
        Assert.Contains("403", await ReadBodyAsync(context));
    }

    [Fact]
    public async Task 缺失header但Query携带一致clientid应放行()
    {
        // SSE EventSource 无法携带自定义 header，走 Query 传参（前端 message.ts 已追加 clientid query）
        var called = false;
        var context = AuthedContext();
        context.Request.Query = new QueryCollection(
            new Dictionary<string, Microsoft.Extensions.Primitives.StringValues>
            {
                [TokenConstants.ClientId] = "client-a"
            });

        var policy = new ClientPolicy("client-a", true, ["/**"], []);
        await Build(() => called = true).InvokeAsync(
            WithPolicyReader(context, new FakeClientPolicyReader(policy)), new FakeClientInfo("10.0.0.1"));

        Assert.True(called);
    }

    [Fact]
    public async Task 未登记客户端应拒绝且不得受FailOpen影响()
    {
        var called = false;
        var context = AuthedContext();
        context.Request.Headers[TokenConstants.ClientId] = "client-a";

        await Build(() => called = true, failOpen: true).InvokeAsync(
            WithPolicyReader(context, new FakeClientPolicyReader(null)), new FakeClientInfo("10.0.0.1"));

        Assert.False(called);
        Assert.Contains("客户端不存在或已停用", await ReadBodyAsync(context));
        Assert.Contains("403", await ReadBodyAsync(context));
    }

    [Fact]
    public async Task 携带不一致clientid应拒绝()
    {
        var called = false;
        var context = AuthedContext();
        context.Request.Headers[TokenConstants.ClientId] = "client-b";

        await Build(() => called = true).InvokeAsync(
            WithPolicyReader(context, new FakeClientPolicyReader(null)), new FakeClientInfo("10.0.0.1"));

        Assert.False(called);
        Assert.Contains("客户端id无效", await ReadBodyAsync(context));
    }

    [Fact]
    public async Task 匿名请求应跳过校验()
    {
        var called = false;
        var context = new DefaultHttpContext();
        context.Request.Path = "/auth/login";
        context.Response.Body = new MemoryStream();

        await Build(() => called = true).InvokeAsync(context, new FakeClientInfo("10.0.0.1"));

        Assert.True(called);
    }

    [Fact]
    public async Task Token无clientid声明应跳过校验()
    {
        var called = false;
        var context = new DefaultHttpContext();
        context.Request.Path = "/system/user/list";
        context.Response.Body = new MemoryStream();
        context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "1")], "test"));

        await Build(() => called = true).InvokeAsync(context, new FakeClientInfo("10.0.0.1"));

        Assert.True(called);
    }

    [Theory]
    [InlineData("biz", "pc")]
    [InlineData("biz", "app")]
    public async Task 宽路径策略也不能让业务客户端访问未放行的治理端点(string domain, string device)
    {
        var called = false;
        var context = AuthedContext();
        context.Request.Headers[TokenConstants.ClientId] = "client-a";
        WithEndpoint(context, typeof(GovernanceController), nameof(GovernanceController.List));
        var policy = new ClientPolicy("client-a", true, ["/**"], [])
        {
            Domain = domain,
            DeviceType = device
        };

        await Build(() => called = true).InvokeAsync(
            WithPolicyReader(context, new FakeClientPolicyReader(policy)), new FakeClientInfo("10.0.0.1"));

        Assert.False(called);
        Assert.Contains("客户端域或设备类型", await ReadBodyAsync(context));
    }

    [Theory]
    [InlineData("biz", "pc", true)]
    [InlineData("biz", "app", true)]
    [InlineData("admin", "app", true)]
    public async Task 业务端点按操作级域与设备策略放行(string domain, string device, bool expected)
    {
        var called = false;
        var context = AuthedContext();
        context.Request.Path = "/workflow/task/pageByTaskWait";
        context.Request.Headers[TokenConstants.ClientId] = "client-a";
        WithEndpoint(context, typeof(BusinessController), nameof(BusinessController.Business));
        var policy = new ClientPolicy("client-a", true, ["/workflow/**"], [])
        {
            Domain = domain,
            DeviceType = device
        };

        await Build(() => called = true).InvokeAsync(
            WithPolicyReader(context, new FakeClientPolicyReader(policy)), new FakeClientInfo("10.0.0.1"));

        Assert.Equal(expected, called);
    }

    [Fact]
    public async Task 操作级pc限制应覆盖控制器的业务放行()
    {
        var called = false;
        var context = AuthedContext();
        context.Request.Path = "/system/menu/getRouters";
        context.Request.Headers[TokenConstants.ClientId] = "client-a";
        WithEndpoint(context, typeof(BusinessController), nameof(BusinessController.PcOnly));
        var policy = new ClientPolicy("client-a", true, ["/**"], [])
        {
            Domain = "biz",
            DeviceType = "app"
        };

        await Build(() => called = true).InvokeAsync(
            WithPolicyReader(context, new FakeClientPolicyReader(policy)), new FakeClientInfo("10.0.0.1"));

        Assert.False(called);
    }

    [Theory]
    [InlineData(typeof(SseController), nameof(SseController.Connect), "admin", "pc", true)]
    [InlineData(typeof(SseController), nameof(SseController.Connect), "biz", "pc", true)]
    [InlineData(typeof(SseController), nameof(SseController.Connect), "biz", "app", true)]
    [InlineData(typeof(WorkflowFormUploadController), nameof(WorkflowFormUploadController.Upload), "admin", "pc", true)]
    [InlineData(typeof(WorkflowFormUploadController), nameof(WorkflowFormUploadController.Upload), "biz", "app", true)]
    [InlineData(typeof(SysUserOnlineController), nameof(SysUserOnlineController.RegisterPushToken), "biz", "app", true)]
    [InlineData(typeof(SysUserOnlineController), nameof(SysUserOnlineController.RemovePushToken), "biz", "app", true)]
    [InlineData(typeof(SysUserOnlineController), nameof(SysUserOnlineController.RegisterPushToken), "biz", "pc", false)]
    [InlineData(typeof(SysUserOnlineController), nameof(SysUserOnlineController.RemovePushToken), "admin", "app", false)]
    // APP 首页入口目录依赖 getRouters（deviceType=app 由 Handler 按 Mobile 剪枝）
    [InlineData(typeof(SysMenuController), nameof(SysMenuController.GetRouters), "biz", "app", true)]
    [InlineData(typeof(SysMenuController), nameof(SysMenuController.GetRouters), "biz", "pc", true)]
    [InlineData(typeof(SysMenuController), nameof(SysMenuController.GetRouters), "admin", "pc", true)]
    // AI 对话是业务普惠入口：三端共用（治理端点仍只放行 admin/pc）
    [InlineData(typeof(AiChatController), nameof(AiChatController.Config), "biz", "pc", true)]
    [InlineData(typeof(AiChatController), nameof(AiChatController.Config), "biz", "app", true)]
    [InlineData(typeof(AiChatController), nameof(AiChatController.Chat), "biz", "pc", true)]
    [InlineData(typeof(AiChatController), nameof(AiChatController.ChatStream), "biz", "app", true)]
    [InlineData(typeof(AiChatController), nameof(AiChatController.UploadAttachment), "biz", "pc", true)]
    [InlineData(typeof(AiChatController), nameof(AiChatController.UploadAttachment), "biz", "app", true)]
    [InlineData(typeof(AiSessionController), nameof(AiSessionController.List), "biz", "pc", true)]
    [InlineData(typeof(AiSessionController), nameof(AiSessionController.Turns), "biz", "app", true)]
    // 但治理端点不得因"同前缀"被一并放行
    [InlineData(typeof(AiModelController), nameof(AiModelController.List), "biz", "pc", false)]
    [InlineData(typeof(AiModelController), nameof(AiModelController.List), "biz", "app", false)]
    public async Task 实时连接表单附件与推送端点按真实客户端声明放行(
        Type controller, string action, string domain, string device, bool expected)
    {
        var called = false;
        var context = AuthedContext();
        context.Request.Path = "/client-access-test";
        context.Request.Headers[TokenConstants.ClientId] = "client-a";
        WithEndpoint(context, controller, action);
        var policy = new ClientPolicy("client-a", true, ["/**"], [])
        {
            Domain = domain,
            DeviceType = device
        };

        await Build(() => called = true).InvokeAsync(
            WithPolicyReader(context, new FakeClientPolicyReader(policy)), new FakeClientInfo("10.0.0.1"));

        Assert.Equal(expected, called);
    }

    [Theory]
    [InlineData(typeof(FlowFormController), nameof(FlowFormController.Startable), "biz", "pc", true)]
    [InlineData(typeof(FlowFormController), nameof(FlowFormController.Startable), "biz", "app", true)]
    [InlineData(typeof(FlowFormController), nameof(FlowFormController.StartableForm), "biz", "pc", true)]
    [InlineData(typeof(FlowFormController), nameof(FlowFormController.StartableForm), "biz", "app", true)]
    [InlineData(typeof(FlowFormController), nameof(FlowFormController.Start), "biz", "pc", true)]
    [InlineData(typeof(FlowFormController), nameof(FlowFormController.Start), "biz", "app", true)]
    [InlineData(typeof(FlowFormController), nameof(FlowFormController.OptionSources), "biz", "pc", true)]
    [InlineData(typeof(FlowFormController), nameof(FlowFormController.OptionSources), "biz", "app", true)]
    [InlineData(typeof(FlowFormController), nameof(FlowFormController.Options), "biz", "pc", true)]
    [InlineData(typeof(FlowFormController), nameof(FlowFormController.Options), "biz", "app", true)]
    [InlineData(typeof(FlowFormController), nameof(FlowFormController.Startable), "admin", "app", true)]
    [InlineData(typeof(FlowFormController), nameof(FlowFormController.StartableForm), "admin", "app", true)]
    [InlineData(typeof(FlowFormController), nameof(FlowFormController.Start), "admin", "app", true)]
    [InlineData(typeof(FlowFormController), nameof(FlowFormController.OptionSources), "admin", "app", true)]
    [InlineData(typeof(FlowFormController), nameof(FlowFormController.Options), "admin", "app", true)]
    [InlineData(typeof(FlowTaskController), nameof(FlowTaskController.StartWorkFlow), "biz", "pc", true)]
    [InlineData(typeof(FlowTaskController), nameof(FlowTaskController.StartWorkFlow), "biz", "app", true)]
    [InlineData(typeof(FlowTaskController), nameof(FlowTaskController.StartWorkFlow), "admin", "app", true)]
    public async Task 在线发起与远程选项端点按真实客户端声明放行(
        Type controller, string action, string domain, string device, bool expected)
    {
        var called = false;
        var context = AuthedContext();
        context.Request.Path = "/workflow/form/startable";
        context.Request.Headers[TokenConstants.ClientId] = "client-a";
        WithEndpoint(context, controller, action);
        var policy = new ClientPolicy("client-a", true, ["/**"], [])
        {
            Domain = domain,
            DeviceType = device
        };

        await Build(() => called = true).InvokeAsync(
            WithPolicyReader(context, new FakeClientPolicyReader(policy)), new FakeClientInfo("10.0.0.1"));

        Assert.Equal(expected, called);
    }

    [Fact]
    public void 业务端与APP种子路径必须通过真实匹配器且不扩大治理权限()
    {
        var clients = InstallSeedData.Clients.ToDictionary(client => client.ClientKey);
        string[] sharedPaths =
        [
            "/system/business-app/my", "/workflow/form/upload", "/workflow/designer/user-options",
            "/workflow/task/mobile/123", "/workflow/designer/execute/handle",
            "/workflow/task/getBackTaskNode/123/apply", "/workflow/instance/flowHisTaskList/456",
            "/workflow/form/startable", "/workflow/form/startable/123", "/workflow/form/start",
            "/workflow/form/options", "/workflow/form/options/demo-source",
            "/workflow/task/startWorkFlow", "/monitor/online/myself/push-token", "/resource/message/box",
            // 文档中心（三端共用 API 包）：列表/详情/下载/分类/回收站
            "/document/list", "/document/400/download", "/document/policy", "/document/category/tree",
            "/document/recycle/list", "/document/recycle/policy", "/document/400/favorite",
            // 办理人选择与回显由三端办理页共用
            "/workflow/designer/handler-result", "/workflow/designer/handler-feedback",
            // 品牌参数：业务端与 APP 启动即读
            "/system/config/configKey/sys.brand.name",
            // AI 对话（业务端与 APP 共用同一组路径）
            "/ai/config", "/ai/chat", "/ai/chat/stream", "/ai/preference", "/ai/consent",
            "/ai/session/list", "/ai/session/demo/turns", "/ai/attachment",
            "/ai/quota/my", "/ai/tool/action/1/confirm", "/ai/tool/action/1/cancel"
        ];
        // 字典数据读取（三端共用）：type/{dictType}、types、version 在 APP 端也会调用
        sharedPaths = [.. sharedPaths,
            "/system/dict/data/type/document_status", "/system/dict/data/types", "/system/dict/data/version"];
        string[] forbiddenPaths =
        [
            "/system/user/list", "/system/business-app/index", "/workflow/definition/list",
            "/workflow/form/delete", "/monitor/online/list",
            // AI 治理端点不得因放行对话路径而扩大
            "/ai/model/list", "/ai/agent/list", "/ai/knowledge/list", "/ai/mcp/server/list",
            "/ai/quota/page", "/ai/tool/list", "/ai/tool/grant"
        ];
        string[] appForbiddenPaths =
        [
            // 字典治理端点（类型/数据列表、增删改、缓存刷新）不得因放行字典读取而扩大
            "/system/dict/type/list", "/system/dict/data/list", "/system/dict/type/optionselect",
            "/system/dict/type/refreshCache"
        ];

        foreach (var key in new[] { "biz", "app" })
        {
            var rules = SysClient.SplitRules(clients[key].AccessPath, SysClient.NormalizeAccessPath);
            Assert.All(sharedPaths, path => Assert.True(ClientPolicyMatcher.MatchAnyPath(rules, path), $"{key}: {path}"));
            Assert.All(forbiddenPaths,
                path => Assert.False(ClientPolicyMatcher.MatchAnyPath(rules, path), $"{key}: {path}"));
        }

        var appRules = SysClient.SplitRules(clients["app"].AccessPath, SysClient.NormalizeAccessPath);
        // APP 首页入口目录由 getRouters（deviceType=app 剪枝）驱动，必须放行
        Assert.True(ClientPolicyMatcher.MatchAnyPath(appRules, "/system/menu/getRouters"));
        Assert.False(ClientPolicyMatcher.MatchAnyPath(appRules, "/workflow/leave/list"));
        // 治理接口不得因放行 getRouters 而扩大
        Assert.False(ClientPolicyMatcher.MatchAnyPath(appRules, "/system/menu/list"));
        // 字典治理接口不得因放行字典读取而扩大
        Assert.All(appForbiddenPaths,
            path => Assert.False(ClientPolicyMatcher.MatchAnyPath(appRules, path), $"app: {path}"));
    }

    /// <summary>
    /// 三端共用端点必须显式声明客户端域/设备：未声明时 ClientIdCheckMiddleware 回落到默认
    /// admin/pc，业务端（mud-biz-2026，domain=biz）与 APP（domain=biz、device=app）会被拒成
    /// 「客户端域或设备类型不允许访问该接口」——生产日志已出现文档中心 /document/* 的此类 403。
    /// </summary>
    [Theory]
    [InlineData(typeof(DocumentController), nameof(DocumentController.List), "biz", "pc", true)]
    [InlineData(typeof(DocumentController), nameof(DocumentController.List), "biz", "app", true)]
    [InlineData(typeof(DocumentController), nameof(DocumentController.Policy), "biz", "pc", true)]
    [InlineData(typeof(DocumentController), nameof(DocumentController.Download), "biz", "app", true)]
    [InlineData(typeof(DocumentController), nameof(DocumentController.List), "admin", "pc", true)]
    [InlineData(typeof(SysDictDataController), nameof(SysDictDataController.DictType), "biz", "pc", true)]
    [InlineData(typeof(SysDictDataController), nameof(SysDictDataController.DictType), "biz", "app", true)]
    [InlineData(typeof(SysDictDataController), nameof(SysDictDataController.DictTypes), "biz", "app", true)]
    [InlineData(typeof(SysDictDataController), nameof(SysDictDataController.Version), "biz", "app", true)]
    [InlineData(typeof(FlowDesignerController), nameof(FlowDesignerController.HandlerResult), "biz", "pc", true)]
    [InlineData(typeof(FlowDesignerController), nameof(FlowDesignerController.HandlerFeedback), "biz", "app", true)]
    // 品牌参数（sys.brand.*）三端启动即读
    [InlineData(typeof(SysConfigController), nameof(SysConfigController.GetConfigKey), "biz", "app", true)]
    [InlineData(typeof(SysConfigController), nameof(SysConfigController.GetConfigKey), "biz", "pc", true)]
    // AI 对话「我的额度」与工具提案确认/取消：业务端与 APP 对话页共用
    [InlineData(typeof(AiQuotaController), nameof(AiQuotaController.My), "biz", "pc", true)]
    [InlineData(typeof(AiQuotaController), nameof(AiQuotaController.My), "biz", "app", true)]
    [InlineData(typeof(AiToolController), nameof(AiToolController.ConfirmAction), "biz", "pc", true)]
    [InlineData(typeof(AiToolController), nameof(AiToolController.ConfirmAction), "biz", "app", true)]
    [InlineData(typeof(AiToolController), nameof(AiToolController.CancelAction), "biz", "pc", true)]
    [InlineData(typeof(AiToolController), nameof(AiToolController.CancelAction), "biz", "app", true)]
    public async Task 文档字典与办理人选择端点按真实客户端声明放行(
        Type controller, string action, string domain, string device, bool expected)
    {
        var called = false;
        var context = AuthedContext();
        context.Request.Path = "/document/list";
        context.Request.Headers[TokenConstants.ClientId] = "client-a";
        WithEndpoint(context, controller, action);
        var policy = new ClientPolicy("client-a", true, ["/**"], [])
        {
            Domain = domain,
            DeviceType = device
        };

        await Build(() => called = true).InvokeAsync(
            WithPolicyReader(context, new FakeClientPolicyReader(policy)), new FakeClientInfo("10.0.0.1"));

        Assert.Equal(expected, called);
    }

    private sealed class GovernanceController
    {
        public static void List() { }
    }

    [ClientAccess("admin,biz", "pc,app")]
    private sealed class BusinessController
    {
        public static void Business() { }

        [ClientAccess("admin,biz", "pc")]
        public static void PcOnly() { }
    }

    [Fact]
    public async Task 策略读取失败默认应拒绝()
    {
        var called = false;
        var context = AuthedContext();
        context.Request.Headers[TokenConstants.ClientId] = "client-a";

        await Build(() => called = true).InvokeAsync(
            WithPolicyReader(context, new ThrowingPolicyReader()), new FakeClientInfo("10.0.0.1"));

        Assert.False(called);
        Assert.Contains("客户端策略校验暂不可用", await ReadBodyAsync(context));
    }

    [Fact]
    public async Task 策略读取失败且FailOpen为真应放行()
    {
        var called = false;
        var context = AuthedContext();
        context.Request.Headers[TokenConstants.ClientId] = "client-a";

        await Build(() => called = true, failOpen: true).InvokeAsync(
            WithPolicyReader(context, new ThrowingPolicyReader()), new FakeClientInfo("10.0.0.1"));

        Assert.True(called);
    }

    [Fact]
    public async Task 策略读取失败且FailOpen为假应拒绝()
    {
        var called = false;
        var context = AuthedContext();
        context.Request.Headers[TokenConstants.ClientId] = "client-a";

        await Build(() => called = true, failOpen: false).InvokeAsync(
            WithPolicyReader(context, new ThrowingPolicyReader()), new FakeClientInfo("10.0.0.1"));

        Assert.False(called);
        Assert.Contains("客户端策略校验暂不可用", await ReadBodyAsync(context));
    }
}
