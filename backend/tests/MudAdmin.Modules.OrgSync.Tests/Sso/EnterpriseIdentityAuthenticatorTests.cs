using System.Net;
using System.Text;

using NSubstitute;

using MudAdmin.Api.Contracts.OrgSync;
using MudAdmin.Modules.OrgSync.Application.Ports;
using MudAdmin.Modules.OrgSync.Domain;
using MudAdmin.Modules.OrgSync.Options;
using MudAdmin.Modules.OrgSync.Providers.DingTalk;
using MudAdmin.Modules.OrgSync.Providers.Feishu;
using MudAdmin.Modules.OrgSync.Providers.WeCom;
using MudAdmin.Modules.OrgSync.Sso;
using MudAdmin.Modules.OrgSync.Sso.DingTalk;
using MudAdmin.Modules.OrgSync.Sso.Feishu;
using MudAdmin.Modules.OrgSync.Sso.WeCom;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.OrgSync.Tests.Sso;

/// <summary>
/// 企业登录身份认证测试：三家授权地址参数、换码字段归一化、错误码透传与凭据边界
/// （密钥不进查询串/异常文案）。出站调用由回放型假处理器承接，不连网。
/// </summary>
public sealed class EnterpriseIdentityAuthenticatorTests
{
    private const string Source = "feishu:12";

    private static readonly OrgSyncSourceConnection Connection = new(
        SourceId: 12,
        Provider: FeishuOrgSyncProvider.Code,
        AppKey: "cli_test",
        CorpId: null,
        AgentId: null,
        AppSecret: "secret_test",
        RedirectUri: "https://admin.example.com/social-callback");

    // ── 飞书 ────────────────────────────────────────────────────────

    [Fact]
    public async Task 飞书授权地址应带应用标识与回调且不含密钥()
    {
        var handler = new RouterHandler(_ => Json(HttpStatusCode.OK, "{}"));
        var authenticator = CreateFeishu(handler, Connection);

        var url = await authenticator.BuildAuthorizeUrl(Source, "STATE");

        Assert.StartsWith("https://open.feishu.cn/open-apis/authen/v1/authorize?", url, StringComparison.Ordinal);
        Assert.Contains("app_id=cli_test", url, StringComparison.Ordinal);
        Assert.Contains("redirect_uri=https%3A%2F%2Fadmin.example.com%2Fsocial-callback", url, StringComparison.Ordinal);
        Assert.Contains("state=STATE", url, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", url, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task 飞书未配置回调地址应拒绝发起授权()
    {
        var authenticator = CreateFeishu(new RouterHandler(_ => Json(HttpStatusCode.OK, "{}")),
            Connection with { RedirectUri = null });

        var exception = await Assert.ThrowsAsync<ServiceException>(
            () => authenticator.BuildAuthorizeUrl(Source, "STATE"));
        Assert.Contains("回调地址未配置", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 飞书同步源未配置应提示暂不支持()
    {
        var authenticator = CreateFeishu(new RouterHandler(_ => Json(HttpStatusCode.OK, "{}")), null);

        var exception = await Assert.ThrowsAsync<ServiceException>(
            () => authenticator.BuildAuthorizeUrl(Source, "STATE"));
        Assert.Contains("暂不支持", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 飞书换码应优先租户用户标识并归一化资料()
    {
        var handler = new RouterHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/open-apis/authen/v2/oauth/token" => Json(HttpStatusCode.OK,
                """{"code":0,"msg":"ok","data":{"access_token":"u-token","expires_in":7200}}"""),
            "/open-apis/authen/v1/user_info" => Json(HttpStatusCode.OK,
                """
                {"code":0,"msg":"ok","data":{
                  "user_id":"u-1001","open_id":"ou_1","union_id":"on_1","name":"张三","nickname":"三",
                  "email":"zhangsan@example.com","enterprise_email":"","mobile":"13800000001",
                  "avatar_url":"https://example.com/a.png"}}
                """),
            _ => Json(HttpStatusCode.OK, "{}")
        });
        var authenticator = CreateFeishu(handler, Connection);

        var identity = await authenticator.ExchangeAsync(Source, "CODE", CancellationToken.None);

        // user_id 为租户内跨应用稳定标识，优先于 open_id（与通讯录 Provider 同源同值）
        Assert.Equal("u-1001", identity.ExternalUserId);
        Assert.Equal("on_1", identity.UnionId);
        Assert.Equal("u-1001", identity.UserName);
        Assert.Equal("三", identity.NickName);
        Assert.Equal("zhangsan@example.com", identity.Email);
        Assert.Equal("13800000001", identity.Mobile);
        Assert.Equal("https://example.com/a.png", identity.Avatar);

        var tokenRequest = Assert.Single(handler.Requests, request =>
            request.RequestUri!.AbsolutePath == "/open-apis/authen/v2/oauth/token");
        Assert.DoesNotContain("secret_test", tokenRequest.RequestUri!.Query, StringComparison.Ordinal);
        var userInfoRequest = Assert.Single(handler.Requests, request =>
            request.RequestUri!.AbsolutePath == "/open-apis/authen/v1/user_info");
        Assert.Contains("Bearer u-token", userInfoRequest.Headers.Authorization?.ToString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task 飞书缺少租户标识时应回退开放平台标识()
    {
        var handler = new RouterHandler(request => request.RequestUri!.AbsolutePath.EndsWith("oauth/token",
            StringComparison.Ordinal)
            ? Json(HttpStatusCode.OK, """{"code":0,"msg":"ok","data":{"access_token":"u-token"}}""")
            : Json(HttpStatusCode.OK, """{"code":0,"msg":"ok","data":{"open_id":"ou_2","name":"李四"}}"""));

        var identity = await CreateFeishu(handler, Connection).ExchangeAsync(Source, "CODE", CancellationToken.None);

        Assert.Equal("ou_2", identity.ExternalUserId);
        Assert.Equal("李四", identity.NickName);
    }

    [Fact]
    public async Task 飞书令牌业务错误码应透传平台描述()
    {
        var handler = new RouterHandler(_ =>
            Json(HttpStatusCode.OK, """{"code":10014,"msg":"app_access_token invalid"}"""));

        var exception = await Assert.ThrowsAsync<ServiceException>(
            () => CreateFeishu(handler, Connection).ExchangeAsync(Source, "CODE", CancellationToken.None));
        Assert.Contains("app_access_token invalid", exception.Message, StringComparison.Ordinal);
    }

    // ── 企业微信 ────────────────────────────────────────────────────

    [Fact]
    public async Task 企微授权地址应以企业标识发起且省略可选代理标识()
    {
        var connection = Connection with { Provider = WeComOrgSyncProvider.Code, CorpId = "ww-corp", AgentId = null };
        var handler = new RouterHandler(_ => Json(HttpStatusCode.OK, "{}"));

        var url = await CreateWeCom(handler, connection).BuildAuthorizeUrl(Source, "STATE");

        Assert.StartsWith("https://login.work.weixin.qq.com/wwlogin/sso/login?", url, StringComparison.Ordinal);
        Assert.Contains("login_type=CorpApp", url, StringComparison.Ordinal);
        Assert.Contains("appid=ww-corp", url, StringComparison.Ordinal);
        Assert.DoesNotContain("agentid=", url, StringComparison.Ordinal);
        Assert.Contains("state=STATE", url, StringComparison.Ordinal);
        Assert.DoesNotContain("corpsecret", url, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task 企微换码应经成员身份与详情两次查询归一化()
    {
        var handler = new RouterHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/cgi-bin/gettoken" => Json(HttpStatusCode.OK,
                """{"errcode":0,"errmsg":"ok","access_token":"ww-token"}"""),
            "/cgi-bin/auth/getuserinfo" => Json(HttpStatusCode.OK,
                """{"errcode":0,"errmsg":"ok","userid":"zhangshan"}"""),
            "/cgi-bin/user/get" => Json(HttpStatusCode.OK,
                """
                {"errcode":0,"errmsg":"ok","userid":"zhangshan","name":"张三","alias":"三",
                 "email":"zhangsan@example.com","mobile":"13800000001","avatar":"https://example.com/w.png"}
                """),
            _ => Json(HttpStatusCode.OK, "{}")
        });
        var connection = Connection with { Provider = WeComOrgSyncProvider.Code, CorpId = "ww-corp" };

        var identity = await CreateWeCom(handler, connection).ExchangeAsync(Source, "CODE", CancellationToken.None);

        Assert.Equal("zhangshan", identity.ExternalUserId);
        Assert.Equal("张三", identity.NickName);
        Assert.Equal("zhangsan@example.com", identity.Email);
        Assert.Equal("13800000001", identity.Mobile);
        Assert.Equal("https://example.com/w.png", identity.Avatar);

        var tokenRequest = Assert.Single(handler.Requests, request =>
            request.RequestUri!.AbsolutePath == "/cgi-bin/gettoken");
        Assert.Contains("corpid=ww-corp", tokenRequest.RequestUri!.Query, StringComparison.Ordinal);
        // 企微官方强制 gettoken 走查询串传密钥；授权地址（见上例）仍不得携带
        Assert.Contains("corpsecret=secret_test", tokenRequest.RequestUri!.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 企微成员身份接口业务错误应抛服务异常()
    {
        var handler = new RouterHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/cgi-bin/gettoken" => Json(HttpStatusCode.OK,
                """{"errcode":0,"errmsg":"ok","access_token":"ww-token"}"""),
            _ => Json(HttpStatusCode.OK, """{"errcode":45009,"errmsg":"api freq out of limit"}""")
        });

        var exception = await Assert.ThrowsAsync<ServiceException>(
            () => CreateWeCom(handler, Connection with { Provider = WeComOrgSyncProvider.Code })
                .ExchangeAsync(Source, "CODE", CancellationToken.None));
        Assert.Contains("45009", exception.Message, StringComparison.Ordinal);
    }

    // ── 钉钉 ────────────────────────────────────────────────────────

    [Fact]
    public async Task 钉钉授权地址应携带客户端标识与授权范围()
    {
        var handler = new RouterHandler(_ => Json(HttpStatusCode.OK, "{}"));

        var url = await CreateDingTalk(handler, Connection with { Provider = DingTalkOrgSyncProvider.Code })
            .BuildAuthorizeUrl(Source, "STATE");

        Assert.StartsWith("https://login.dingtalk.com/oauth2/auth?", url, StringComparison.Ordinal);
        Assert.Contains("client_id=cli_test", url, StringComparison.Ordinal);
        Assert.Contains("scope=openid", url, StringComparison.Ordinal);
        Assert.Contains("prompt=consent", url, StringComparison.Ordinal);
        Assert.Contains("state=STATE", url, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", url, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task 钉钉换码应携带用户访问令牌拉取本人资料()
    {
        var handler = new RouterHandler(request => request.RequestUri!.AbsolutePath switch
        {
            "/v1.0/oauth2/userAccessToken" => Json(HttpStatusCode.OK,
                """{"accessToken":"ding-user-token","expireIn":7200}"""),
            "/v1.0/contact/users/me" => Json(HttpStatusCode.OK,
                """
                {"unionId":"union-1","openId":"oadm_1","nick":"三","avatarUrl":"https://example.com/d.png",
                 "email":"zhangsan@example.com","mobile":"13800000001"}
                """),
            _ => Json(HttpStatusCode.OK, "{}")
        });

        var identity = await CreateDingTalk(handler, Connection with { Provider = DingTalkOrgSyncProvider.Code })
            .ExchangeAsync(Source, "CODE", CancellationToken.None);

        Assert.Equal("union-1", identity.ExternalUserId);
        Assert.Equal("union-1", identity.UnionId);
        Assert.Equal("三", identity.NickName);
        Assert.Equal("zhangsan@example.com", identity.Email);

        var userInfoRequest = Assert.Single(handler.Requests, request =>
            request.RequestUri!.AbsolutePath == "/v1.0/contact/users/me");
        Assert.Contains("ding-user-token",
            userInfoRequest.Headers.GetValues("x-acs-dingtalk-access-token").Single(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task 钉钉缺少联合标识应抛服务异常()
    {
        var handler = new RouterHandler(request => request.RequestUri!.AbsolutePath.EndsWith("userAccessToken",
            StringComparison.Ordinal)
            ? Json(HttpStatusCode.OK, """{"accessToken":"ding-user-token","expireIn":7200}""")
            : Json(HttpStatusCode.OK, """{"nick":"三"}"""));

        var exception = await Assert.ThrowsAsync<ServiceException>(
            () => CreateDingTalk(handler, Connection with { Provider = DingTalkOrgSyncProvider.Code })
                .ExchangeAsync(Source, "CODE", CancellationToken.None));
        Assert.Contains("unionId/openId", exception.Message, StringComparison.Ordinal);
    }

    // ── 同步源连接解析 ──────────────────────────────────────────────

    [Fact]
    public async Task 连接解析应为企微回填企业标识并带上回调()
    {
        // 同步源主键即带源标识完整串（多企业区分），登录 source 必须与之完全一致
        var source = OrgSyncSource.Create("wecom:7", "wecom", "企微测试",
            "ww-corp", "ww-secret", true, true, true, null);
        var connector = CreateConnector(source);

        var connection = await connector.ResolveAsync("wecom:7");

        Assert.NotNull(connection);
        Assert.Equal(WeComOrgSyncProvider.Code, connection.Provider);
        Assert.Equal("ww-corp", connection.AppKey);
        Assert.Equal("ww-corp", connection.CorpId);
        Assert.Equal("ww-secret", connection.AppSecret);
        Assert.Equal("https://admin.example.com/social-callback", connection.RedirectUri);
    }

    [Fact]
    public async Task 连接解析对飞书不回填企业标识()
    {
        var source = OrgSyncSource.Create("feishu:3", "feishu", "飞书测试",
            "cli_x", "secret_x", true, true, true, null);

        var connection = await CreateConnector(source).ResolveAsync("feishu:3");

        Assert.NotNull(connection);
        Assert.Null(connection.CorpId);
        Assert.Equal("cli_x", connection.AppKey);
    }

    [Fact]
    public async Task 连接解析未命中或已停用应返回空()
    {
        var enabled = OrgSyncSource.Create(FeishuOrgSyncProvider.Code, "feishu", "启用",
            "a", "b", true, true, true, null);
        var disabled = OrgSyncSource.Create(FeishuOrgSyncProvider.Code, "feishu-off", "停用",
            "a", "b", false, true, true, null);
        var connector = CreateConnector(enabled, disabled);

        Assert.NotNull(await connector.ResolveAsync("feishu"));
        Assert.Null(await connector.ResolveAsync("feishu-missing"));
        Assert.Null(await connector.ResolveAsync("feishu-off"));
        Assert.Null(await connector.ResolveAsync(""));
    }

    // ── 工具 ────────────────────────────────────────────────────────

    private static FeishuIdentityAuthenticator CreateFeishu(RouterHandler handler,
        OrgSyncSourceConnection? connection = null)
    {
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(FeishuOrgSyncProvider.HttpClientName)
            .Returns(new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) });
        return new FeishuIdentityAuthenticator(CreateConnectorReturning(connection), factory);
    }

    private static WeComIdentityAuthenticator CreateWeCom(RouterHandler handler,
        OrgSyncSourceConnection? connection = null)
    {
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(WeComOrgSyncProvider.HttpClientName)
            .Returns(new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) });
        return new WeComIdentityAuthenticator(CreateConnectorReturning(connection), factory);
    }

    private static DingTalkIdentityAuthenticator CreateDingTalk(RouterHandler handler,
        OrgSyncSourceConnection? connection = null)
    {
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(DingTalkOrgSyncProvider.HttpClientName)
            .Returns(new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) });
        return new DingTalkIdentityAuthenticator(CreateConnectorReturning(connection), factory);
    }

    private static IOrgSyncSourceConnector CreateConnectorReturning(OrgSyncSourceConnection? connection)
    {
        var connector = Substitute.For<IOrgSyncSourceConnector>();
        connector.ResolveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(connection));
        return connector;
    }

    private static OrgSyncSourceConnector CreateConnector(params OrgSyncSource[] sources)
    {
        var repository = Substitute.For<IOrgSyncSourceRepository>();
        repository.GetBySourceAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(
                sources.FirstOrDefault(s => s.Source == call.ArgAt<string>(0))));
        // 测试命名空间嵌在 MudAdmin.Modules.OrgSync 下，Options 会被同名子命名空间遮蔽，故全限定
        var options = Microsoft.Extensions.Options.Options.Create(new OrgSyncOptions
        {
            SsoCallbackUrl = "https://admin.example.com/social-callback"
        });
        return new OrgSyncSourceConnector(repository, options);
    }

    private static HttpResponseMessage Json(HttpStatusCode statusCode, string body) =>
        new(statusCode) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    /// <summary>回放型假处理器：按请求路由返回预置报文并记录请求，供鉴权头/查询串断言。</summary>
    private sealed class RouterHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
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
