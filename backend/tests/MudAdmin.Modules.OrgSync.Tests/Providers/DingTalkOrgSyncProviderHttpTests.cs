using System.Net;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using NSubstitute;

using MudAdmin.Modules.OrgSync.Application.Ports;
using MudAdmin.Modules.OrgSync.Providers.DingTalk;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.OrgSync.Tests.Providers;

/// <summary>钉钉 Provider 契约测试：假 Handler 回放报文，覆盖部门递归、用户游标分页与 unionid 去重。</summary>
public sealed class DingTalkOrgSyncProviderHttpTests
{
    private const string TokenPath = "/gettoken";

    private static readonly OrgSyncProviderConnection Connection = new(
        Source: DingTalkOrgSyncProvider.Code,
        DisplayName: "钉钉测试",
        AppId: "appkey-test",
        AppSecret: "appsecret-test",
        SyncDepts: true,
        SyncUsers: true,
        ScopeConfig: null);

    [Fact]
    public async Task 探针应走查询串凭据并在令牌错误时抛服务异常()
    {
        var handler = new FakeDingTalkHandler(_ =>
            Json(HttpStatusCode.OK, """{"errcode":88,"errmsg":"签名错误","access_token":""}"""));

        var exception = await Assert.ThrowsAsync<ServiceException>(() => CreateProvider(handler).ProbeAsync(Connection));
        Assert.Contains("签名错误", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 部门应从根逐层递归拉取并保留父子关系()
    {
        var requested = new List<long>();
        var handler = new FakeDingTalkHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath == TokenPath)
            {
                return Json(HttpStatusCode.OK, """{"errcode":0,"access_token":"at-test"}""");
            }

            if (request.RequestUri.AbsolutePath == "/topapi/v2/department/listsub")
            {
                var body = request.Content!.ReadAsStringAsync().Result;
                var parentId = long.Parse(System.Text.RegularExpressions.Regex.Match(body, "\"dept_id\":(\\d+)").Groups[1].Value);
                requested.Add(parentId);
                var payload = parentId switch
                {
                    1 => """{"errcode":0,"result":{"dept_list":[{"dept_id":2,"parent_id":1,"name":"研发部","order":1},{"dept_id":3,"parent_id":1,"name":"市场部","order":2}]}}""",
                    2 => """{"errcode":0,"result":{"dept_list":[{"dept_id":4,"parent_id":2,"name":"后端组","order":1}]}}""",
                    _ => """{"errcode":0,"result":{"dept_list":[]}}"""
                };
                return Json(HttpStatusCode.OK, payload);
            }

            return Json(HttpStatusCode.OK, """{"errcode":0,"result":{"list":[],"next_cursor":0}}""");
        });
        var provider = CreateProvider(handler);

        var snapshot = await provider.FetchChunkAsync(Connection, null);

        Assert.Equal([1L, 2L, 3L, 4L], requested);
        Assert.Null(snapshot.NextPageToken);
        Assert.Equal(3, snapshot.Depts.Count);
        Assert.Equal("1", Assert.Single(snapshot.Depts, d => d.ExternalDeptId == "2").ParentExternalDeptId);
        Assert.Equal("2", Assert.Single(snapshot.Depts, d => d.ExternalDeptId == "4").ParentExternalDeptId);
    }

    [Fact]
    public async Task 用户应按游标翻页并按unionid去重归一化()
    {
        var requestBodies = new List<string>();
        var handler = new FakeDingTalkHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath == TokenPath)
            {
                return Json(HttpStatusCode.OK, """{"errcode":0,"access_token":"at-test"}""");
            }

            if (request.RequestUri.AbsolutePath == "/topapi/v2/department/listsub")
            {
                return Json(HttpStatusCode.OK,
                    """{"errcode":0,"result":{"dept_list":[{"dept_id":7,"parent_id":1,"name":"一部","order":1},{"dept_id":8,"parent_id":1,"name":"二部","order":2}]}}""");
            }

            var body = request.Content!.ReadAsStringAsync().Result;
            requestBodies.Add(body);
            var isDept7FirstPage = body.Contains("\"dept_id\":7", StringComparison.Ordinal) &&
                                   body.Contains("\"cursor\":0", StringComparison.Ordinal);
            if (isDept7FirstPage)
            {
                return Json(HttpStatusCode.OK, """
                {"errcode":0,"result":{"has_more":true,"next_cursor":10,"list":[
                  {"userid":"u1","unionid":"on-1","name":"张三","nick":"三","email":"zhang@example.com",
                   "mobile":"13800000001","gender":"male","avatarurl":"https://a/1.png","dept_id_list":[7],"active":true},
                  {"userid":"u2","unionid":"on-2","name":"停用者","active":false},
                  {"userid":"u3","name":"无unionid者"}
                ]}}
                """);
            }

            if (body.Contains("\"dept_id\":7", StringComparison.Ordinal))
            {
                return Json(HttpStatusCode.OK, """{"errcode":0,"result":{"has_more":false,"next_cursor":0,"list":[]}}""");
            }

            return Json(HttpStatusCode.OK, """
            {"errcode":0,"result":{"has_more":false,"next_cursor":0,"list":[
              {"userid":"u1","unionid":"on-1","name":"张三","gender":"male","dept_id_list":[7,8],"active":true},
              {"userid":"u4","unionid":"on-4","name":"李四","gender":"female","dept_id_list":[8],"active":true}
            ]}}
            """);
        });

        var snapshot = await CreateProvider(handler).FetchChunkAsync(Connection, null);

        // 跨部门重复的 unionid 只保留一条（以先到的部门查询结果为准）
        Assert.Equal(3, snapshot.Users.Count);
        var zhang = Assert.Single(snapshot.Users, u => u.ExternalUserId == "on-1");
        Assert.Equal("zhang", zhang.UserName);
        Assert.Equal("三", zhang.NickName);
        Assert.Equal("0", zhang.Gender);
        Assert.Equal("https://a/1.png", zhang.AvatarUrl);
        Assert.True(zhang.Enabled);

        var disabled = Assert.Single(snapshot.Users, u => u.ExternalUserId == "on-2");
        Assert.False(disabled.Enabled);
        Assert.True(disabled.RemovedInSource);

        var li = Assert.Single(snapshot.Users, u => u.ExternalUserId == "on-4");
        Assert.Equal("1", li.Gender);
        Assert.Equal(["8"], li.DeptExternalIds);

        Assert.Contains(requestBodies, body => body.Contains("\"dept_id\":7") && body.Contains("\"cursor\":0"));
        Assert.Contains(requestBodies, body => body.Contains("\"dept_id\":7") && body.Contains("\"cursor\":10"));
    }

    [Fact]
    public async Task 拉取接口非成功状态码应抛服务异常()
    {
        var handler = new FakeDingTalkHandler(_ => Json(HttpStatusCode.InternalServerError, "{}"));

        await Assert.ThrowsAsync<ServiceException>(() => CreateProvider(handler).ProbeAsync(Connection));
    }

    private static DingTalkOrgSyncProvider CreateProvider(FakeDingTalkHandler handler)
    {
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(DingTalkOrgSyncProvider.HttpClientName)
            .Returns(new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) });
        return new DingTalkOrgSyncProvider(factory, NullLogger<DingTalkOrgSyncProvider>.Instance);
    }

    private static HttpResponseMessage Json(HttpStatusCode statusCode, string body)
        => new(statusCode)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };

    /// <summary>回放型假处理器：按请求路径返回预置报文，并记录全部请求供断言。</summary>
    private sealed class FakeDingTalkHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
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
