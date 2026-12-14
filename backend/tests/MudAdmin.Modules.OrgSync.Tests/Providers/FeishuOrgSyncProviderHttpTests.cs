using System.Net;
using System.Net.Http.Headers;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using MudAdmin.Modules.OrgSync.Application.Ports;
using MudAdmin.Modules.OrgSync.Providers.Feishu;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.OrgSync.Tests.Providers;

/// <summary>
/// 飞书 Provider 契约测试：假 Handler 回放开放平台报文，覆盖探针、字段归一化、分页与错误码。
/// 真实端点用例需要第三方凭据，缺环境变量显式跳过。
/// </summary>
public sealed class FeishuOrgSyncProviderHttpTests
{
    private const string TokenPath = "/open-apis/auth/v3/tenant_access_token/internal";

    private static readonly OrgSyncProviderConnection Connection = new(
        Source: FeishuOrgSyncProvider.Code,
        DisplayName: "飞书测试",
        AppId: "cli_test",
        AppSecret: "secret_test",
        SyncDepts: true,
        SyncUsers: true,
        ScopeConfig: null);

    [Fact]
    public async Task 探针成功应取到租户令牌且凭据不进查询串()
    {
        var handler = new FakeFeishuHandler(request => request.RequestUri!.AbsolutePath == TokenPath
            ? Json(HttpStatusCode.OK, """{"code":0,"msg":"ok","data":{"tenant_access_token":"t-test","expire":7200}}""")
            : Json(HttpStatusCode.OK, "{}"));
        var provider = CreateProvider(handler);

        await provider.ProbeAsync(Connection);

        var tokenRequest = Assert.Single(handler.Requests);
        Assert.Equal(TokenPath, tokenRequest.RequestUri!.AbsolutePath);
        Assert.False(tokenRequest.RequestUri.Query.Contains("app_secret", StringComparison.Ordinal));
        Assert.True(tokenRequest.Content!.ReadAsStringAsync().Result.Contains("cli_test", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 令牌接口返回业务错误码应抛服务异常()
    {
        var handler = new FakeFeishuHandler(_ =>
            Json(HttpStatusCode.OK, """{"code":99991672,"msg":"invalid app_id"}"""));

        var exception = await Assert.ThrowsAsync<ServiceException>(() => CreateProvider(handler).ProbeAsync(Connection));
        Assert.Contains("invalid app_id", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 令牌接口非成功状态码应抛服务异常()
    {
        var handler = new FakeFeishuHandler(_ => Json(HttpStatusCode.BadGateway, "{}"));

        var exception = await Assert.ThrowsAsync<ServiceException>(() => CreateProvider(handler).ProbeAsync(Connection));
        Assert.Contains("获取租户访问令牌失败", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 拉取应BFS全量归一化部门与用户并合并跨部门归属()
    {
        var handler = new FakeFeishuHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == TokenPath)
            {
                return Json(HttpStatusCode.OK, """{"code":0,"msg":"ok","data":{"tenant_access_token":"t-test"}}""");
            }

            if (path.EndsWith("/contact/v3/departments/0/children", StringComparison.Ordinal))
            {
                if (request.RequestUri.Query.Contains("page_token=root-page-2", StringComparison.Ordinal))
                {
                    return Json(HttpStatusCode.OK, """
                    {"code":0,"msg":"ok","data":{"has_more":false,"departments":[
                      {"open_department_id":"od-gone","parent_department_id":"od-root","name":"已删除部",
                       "status":{"is_deleted":true}},
                      {"open_department_id":"od-child","parent_department_id":"od-root","name":"子部门",
                       "status":{"is_deleted":false}}
                    ]}}
                    """);
                }

                return Json(HttpStatusCode.OK, """
                {"code":0,"msg":"ok","data":{"has_more":true,"page_token":"root-page-2","departments":[
                  {"open_department_id":"od-root","parent_department_id":"0","name":"飞书科技","order":"100",
                   "leader_user_id":"ou_leader","status":{"is_deleted":false}}
                ]}}
                """);
            }

            if (path.EndsWith("/children", StringComparison.Ordinal))
            {
                return Json(HttpStatusCode.OK, """{"code":0,"msg":"ok","data":{"has_more":false,"departments":[]}}""");
            }

            if (path.EndsWith("/contact/v3/users/find_by_department", StringComparison.Ordinal))
            {
                if (request.RequestUri.Query.Contains("department_id=od-child", StringComparison.Ordinal))
                {
                    return Json(HttpStatusCode.OK, """
                    {"code":0,"msg":"ok","data":{"has_more":false,"items":[
                      {"user_id":"ou_1","name":"张三","department_ids":["od-child"],
                       "status":{"is_resigned":false,"is_exited":false,"is_unjoin":false,"is_frozen":false}}
                    ]}}
                    """);
                }

                return Json(HttpStatusCode.OK, """
                {"code":0,"msg":"ok","data":{"has_more":false,"items":[
                  {"user_id":"ou_1","union_id":"on_1","name":"张三","nickname":"三","employee_no":"E1",
                   "email":"zhangsan@example.com","mobile":"13800000001","gender":1,
                   "department_ids":["od-root"],"leader_user_id":"ou_leader",
                   "status":{"is_resigned":false,"is_exited":false,"is_unjoin":false,"is_frozen":false}},
                  {"open_id":"ou_2","name":"李四","mobile":"13800000002","gender":2,
                   "department_ids":["od-root"],"status":{"is_exited":true}},
                  {"user_id":"ou_3","name":"王五","department_ids":["od-root"],"status":{"is_frozen":true}},
                  {"user_id":"","name":"无外部ID"}
                ]}}
                """);
            }

            return Json(HttpStatusCode.OK, "{}");
        });
        var provider = CreateProvider(handler);

        var snapshot = await provider.FetchChunkAsync(Connection, null);

        Assert.Null(snapshot.NextPageToken);

        var dept = Assert.Single(snapshot.Depts, d => d.ExternalDeptId == "od-root");
        Assert.Equal("od-root", dept.ExternalDeptId);
        Assert.Equal("0", dept.ParentExternalDeptId);
        Assert.Equal(100, dept.OrderNum);
        Assert.Equal("ou_leader", dept.LeaderExternalUserId);
        Assert.True(dept.Enabled);
        var deleted = Assert.Single(snapshot.Depts, d => d.ExternalDeptId == "od-gone");
        Assert.False(deleted.Enabled);
        var child = Assert.Single(snapshot.Depts, d => d.ExternalDeptId == "od-child");
        Assert.Equal("od-root", child.ParentExternalDeptId);
        Assert.True(child.Enabled);

        Assert.Equal(3, snapshot.Users.Count);
        var zhang = snapshot.Users[0];
        Assert.Equal("ou_1", zhang.ExternalUserId);
        Assert.Equal("zhangsan", zhang.UserName);
        // 昵称优先于姓名，姓名仅作昵称缺失时的回退
        Assert.Equal("三", zhang.NickName);
        Assert.Equal("E1", zhang.EmployeeNo);
        Assert.Equal("0", zhang.Gender);
        Assert.Equal(["od-root", "od-child"], zhang.DeptExternalIds);
        Assert.Equal("od-root", zhang.PrimaryDeptExternalId);
        Assert.Equal("ou_leader", zhang.ManagerExternalUserId);
        Assert.True(zhang.Enabled);
        Assert.False(zhang.RemovedInSource);

        var li = snapshot.Users[1];
        Assert.Equal("李四", li.NickName);
        Assert.Equal("ou_2", li.ExternalUserId);
        Assert.False(li.Enabled);
        Assert.True(li.RemovedInSource);

        var wang = snapshot.Users[2];
        Assert.False(wang.Enabled);
        Assert.False(wang.RemovedInSource);

        // 已删除部门不下钻；仅对两个启用部门各发起一次用户查询
        Assert.Equal(2, handler.Requests.Count(request =>
            request.RequestUri!.AbsolutePath.EndsWith("/contact/v3/users/find_by_department", StringComparison.Ordinal)));
        Assert.DoesNotContain(handler.Requests, request =>
            request.RequestUri!.Query.Contains("department_id=od-gone", StringComparison.Ordinal));
    }

    [Fact]
    public async Task 子部门分页应透传分页参数直到末页且快照页标记为空()
    {
        string? seenQuery = null;
        var handler = new FakeFeishuHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath == TokenPath)
            {
                return Json(HttpStatusCode.OK, """{"code":0,"msg":"ok","data":{"tenant_access_token":"t-test"}}""");
            }

            seenQuery = request.RequestUri.Query;
            return Json(HttpStatusCode.OK,
                """{"code":0,"msg":"ok","data":{"has_more":false,"departments":[]}}""");
        });
        var provider = CreateProvider(handler);

        var snapshot = await provider.FetchChunkAsync(Connection, null);

        Assert.Null(snapshot.NextPageToken);
        Assert.Empty(snapshot.Depts);
        Assert.Contains("page_size=50", seenQuery, StringComparison.Ordinal);
        Assert.Contains("department_id_type=open_department_id", seenQuery, StringComparison.Ordinal);
    }

    [SkippableFact]
    [Trait("Category", "E2E")]
    [Trait("Requires", "ThirdParty")]
    public async Task 真实飞书端点应可探针()
    {
        var appId = Environment.GetEnvironmentVariable("MUDADMIN_TEST_FEISHU_APP_ID");
        var appSecret = Environment.GetEnvironmentVariable("MUDADMIN_TEST_FEISHU_APP_SECRET");
        Skip.If(string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(appSecret),
            "未配置 MUDADMIN_TEST_FEISHU_APP_ID / MUDADMIN_TEST_FEISHU_APP_SECRET，跳过飞书实端点验证");

        var connection = Connection with { AppId = appId!, AppSecret = appSecret! };
        await CreateRealProvider().ProbeAsync(connection);
    }

    [SkippableFact]
    [Trait("Category", "E2E")]
    [Trait("Requires", "ThirdParty")]
    public async Task 真实飞书端点应可拉取一页数据()
    {
        var appId = Environment.GetEnvironmentVariable("MUDADMIN_TEST_FEISHU_APP_ID");
        var appSecret = Environment.GetEnvironmentVariable("MUDADMIN_TEST_FEISHU_APP_SECRET");
        Skip.If(string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(appSecret),
            "未配置 MUDADMIN_TEST_FEISHU_APP_ID / MUDADMIN_TEST_FEISHU_APP_SECRET，跳过飞书实端点验证");

        var connection = Connection with { AppId = appId!, AppSecret = appSecret! };
        var snapshot = await CreateRealProvider().FetchChunkAsync(connection, null);
        Assert.NotNull(snapshot);
    }

    private static FeishuOrgSyncProvider CreateProvider(FakeFeishuHandler handler)
    {
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(FeishuOrgSyncProvider.HttpClientName).Returns(client);
        return new FeishuOrgSyncProvider(factory, NullLogger<FeishuOrgSyncProvider>.Instance);
    }

    private static FeishuOrgSyncProvider CreateRealProvider()
    {
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(FeishuOrgSyncProvider.HttpClientName)
            .Returns(new HttpClient { Timeout = TimeSpan.FromSeconds(15) });
        return new FeishuOrgSyncProvider(factory, NullLogger<FeishuOrgSyncProvider>.Instance);
    }

    private static HttpResponseMessage Json(HttpStatusCode statusCode, string body)
    {
        var response = new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return response;
    }

    /// <summary>回放型假处理器：按请求路径返回预置报文，并记录全部请求供断言。</summary>
    private sealed class FakeFeishuHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(responder(request));
        }
    }
}
