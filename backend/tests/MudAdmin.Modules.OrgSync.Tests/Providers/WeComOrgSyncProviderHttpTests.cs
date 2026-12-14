using System.Net;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using MudAdmin.Modules.OrgSync.Application.Ports;
using MudAdmin.Modules.OrgSync.Providers.WeCom;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.OrgSync.Tests.Providers;

/// <summary>企业微信 Provider 契约测试：假 Handler 回放报文，覆盖凭据失败、部门/用户归一化与状态语义。</summary>
public sealed class WeComOrgSyncProviderHttpTests
{
    private const string TokenPath = "/cgi-bin/gettoken";

    private static readonly OrgSyncProviderConnection Connection = new(
        Source: WeComOrgSyncProvider.Code,
        DisplayName: "企微测试",
        AppId: "corpid-test",
        AppSecret: "corpsecret-test",
        SyncDepts: true,
        SyncUsers: true,
        ScopeConfig: null);

    [Fact]
    public async Task 探针应走查询串凭据并在失败时抛服务异常()
    {
        var handler = new FakeWeComHandler(request =>
            request.RequestUri!.AbsolutePath == TokenPath
                ? Json(HttpStatusCode.OK, """{"errcode":0,"errmsg":"ok","access_token":"at-test"}""")
                : Json(HttpStatusCode.OK, "{}"));
        var provider = CreateProvider(handler);

        await provider.ProbeAsync(Connection);

        var tokenRequest = Assert.Single(handler.Requests);
        Assert.Contains("corpid=corpid-test", tokenRequest.RequestUri!.Query, StringComparison.Ordinal);
        Assert.Contains("corpsecret=corpsecret-test", tokenRequest.RequestUri.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 令牌接口业务错误应抛出带原因的服务异常()
    {
        var handler = new FakeWeComHandler(_ =>
            Json(HttpStatusCode.OK, """{"errcode":45009,"errmsg":"api freq out of limit"}"""));

        var exception = await Assert.ThrowsAsync<ServiceException>(() => CreateProvider(handler).ProbeAsync(Connection));
        Assert.Contains("api freq out of limit", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 拉取应归一化部门与用户并按状态区分停用()
    {
        var handler = new FakeWeComHandler(request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == TokenPath)
            {
                return Json(HttpStatusCode.OK, """{"errcode":0,"access_token":"at-test"}""");
            }

            if (path == "/cgi-bin/department/list")
            {
                return Json(HttpStatusCode.OK, """
                {"errcode":0,"department":[
                  {"id":1,"name":"总公司","parentid":0,"order":1,"leader":"zhangsan"},
                  {"id":2,"name":"研发部","parentid":1,"order":2}
                ]}
                """);
            }

            if (path == "/cgi-bin/user/list")
            {
                // 整企业一次全量返回，不按部门重复拉取
                return Json(HttpStatusCode.OK, """
                    {"errcode":0,"userlist":[
                      {"userid":"zhang","name":"张三","alias":"三","email":"zhang@example.com","mobile":"13800000001",
                       "gender":"1","status":"1","department":[2],"main_department":2,"direct_leader":["lisi"]},
                      {"userid":"fired","name":"离职者","status":"5","department":[2]},
                      {"userid":"disabled","name":"禁用者","status":"2","department":[2]},
                      {"userid":"boss","name":"老板","status":"1","department":[1]}
                    ]}
                    """);
            }

            return Json(HttpStatusCode.OK, "{}");
        });
        var provider = CreateProvider(handler);

        var snapshot = await provider.FetchChunkAsync(Connection, null);

        Assert.Null(snapshot.NextPageToken);
        var dept = Assert.Single(snapshot.Depts, d => d.ExternalDeptId == "2");
        Assert.Equal("1", dept.ParentExternalDeptId);
        Assert.Equal("研发部", dept.Name);
        Assert.Equal(2, dept.OrderNum);

        var zhang = Assert.Single(snapshot.Users, u => u.ExternalUserId == "zhang");
        Assert.Equal("zhang", zhang.UserName);
        Assert.Equal("张三", zhang.NickName);
        Assert.Equal("zhang@example.com", zhang.Email);
        Assert.Equal("13800000001", zhang.PhoneNumber);
        Assert.Equal("0", zhang.Gender);
        Assert.Equal(["2"], zhang.DeptExternalIds);
        Assert.Equal("2", zhang.PrimaryDeptExternalId);
        Assert.Equal("lisi", zhang.ManagerExternalUserId);
        Assert.True(zhang.Enabled);

        var userListRequest = Assert.Single(handler.Requests,
            request => request.RequestUri!.AbsolutePath == "/cgi-bin/user/list");
        Assert.Contains("department_id=1", userListRequest.RequestUri!.Query, StringComparison.Ordinal);
        Assert.Contains("fetch_child=1", userListRequest.RequestUri.Query, StringComparison.Ordinal);

        var fired = Assert.Single(snapshot.Users, u => u.ExternalUserId == "fired");
        Assert.False(fired.Enabled);
        Assert.True(fired.RemovedInSource);

        var disabled = Assert.Single(snapshot.Users, u => u.ExternalUserId == "disabled");
        Assert.False(disabled.Enabled);
        Assert.False(disabled.RemovedInSource);
    }

    [Fact]
    public async Task 敏感字段缺失时应回退外部标识账号名且不丢部门归属()
    {
        var handler = new FakeWeComHandler(request =>
            request.RequestUri!.AbsolutePath == TokenPath
                ? Json(HttpStatusCode.OK, """{"errcode":0,"access_token":"at-test"}""")
                : request.RequestUri!.AbsolutePath == "/cgi-bin/department/list"
                    ? Json(HttpStatusCode.OK, """{"errcode":0,"department":[{"id":9,"name":"极简部","parentid":0}]}""")
                    : Json(HttpStatusCode.OK, """
                      {"errcode":0,"userlist":[
                        {"userid":"minimal","name":"极简","status":"1","department":[9],"main_department":9}
                      ]}
                      """));
        var provider = CreateProvider(handler);

        var snapshot = await provider.FetchChunkAsync(Connection, null);

        var user = Assert.Single(snapshot.Users);
        // 姓名含非账号字符被清洗后为空，账号名回退外部标识，昵称保留原姓名
        Assert.Equal("minimal", user.UserName);
        Assert.Equal("极简", user.NickName);
        Assert.Equal("9", user.PrimaryDeptExternalId);
        Assert.Null(user.Email);
        Assert.Equal(["9"], user.DeptExternalIds);
    }

    private static WeComOrgSyncProvider CreateProvider(FakeWeComHandler handler)
    {
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(WeComOrgSyncProvider.HttpClientName)
            .Returns(new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) });
        return new WeComOrgSyncProvider(factory, NullLogger<WeComOrgSyncProvider>.Instance);
    }

    private static HttpResponseMessage Json(HttpStatusCode statusCode, string body)
        => new(statusCode)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };

    /// <summary>回放型假处理器：按请求路径返回预置报文，并记录全部请求供断言。</summary>
    private sealed class FakeWeComHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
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
