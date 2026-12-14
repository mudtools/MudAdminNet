using System.Net;
using System.Net.Http;

using Microsoft.Extensions.Options;

using NSubstitute;

using MudAdmin.Api.Contracts.Auth;
using MudAdmin.Api.Contracts.Caching;
using MudAdmin.Api.Contracts.OrgSync;
using MudAdmin.Identity.Social;
using MudAdmin.SharedKernel.Exceptions;

using MudAdmin.UnitTests.Testing;
namespace MudAdmin.UnitTests.Identity.Social;

/// <summary>
/// 第三方登录 OAuth2 握手提供方测试：state 一次性校验、授权码换令牌、用户信息映射
/// （gitee/github/wechat/qq/weibo/配置兜底），以及微信小程序 jscode2session 凭证校验。
/// 出站调用以桩 HttpMessageHandler 模拟平台响应，不连网；请求在 SendAsync 内快照（体在请求释放前已读取）。
/// </summary>
public class SocialAuthProviderTests
{
    // ── 测试替身 ────────────────────────────────────────────────────

    /// <summary>请求快照：在 SendAsync 内捕获（避免请求/内容被 Dispose 后无法断言）</summary>
    public sealed record RequestSnapshot(HttpMethod Method, string Url, Dictionary<string, string> Headers, string? Body);

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _pending;

        public StubHandler(params HttpResponseMessage[] responses)
        {
            _pending = new Queue<HttpResponseMessage>(responses);
        }

        /// <summary>按序记录的请求快照</summary>
        public List<RequestSnapshot> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, value) in request.Headers)
            {
                headers[key] = string.Join(",", value);
            }
            Requests.Add(new RequestSnapshot(request.Method, request.RequestUri?.ToString() ?? string.Empty, headers, body));
            return _pending.Count > 0
                ? _pending.Dequeue()
                : new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler);
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body) };

    /// <summary>state 缓存返回 source（等于被测来源即通过校验）；stateValue 传 null 模拟失效</summary>
    private static SocialAuthProvider CreateProvider(StubHandler handler, SocialOptions options,
        string? stateValue = null) => CreateProvider(handler, options, _ => stateValue);

    private static SocialAuthProvider CreateProvider(StubHandler handler, SocialOptions options,
        Func<string, string?> stateResolver)
    {
        var cache = Substitute.For<ICacheStore>();
        cache.GetAsync<string>(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => stateResolver(call.ArgAt<string>(0)));
        cache.RemoveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
        return new SocialAuthProvider(Options.Create(options), cache, new StubHttpClientFactory(handler));
    }

    private static SocialOptions OptionsWith(
        IDictionary<string, SocialLoginConfig>? types = null,
        IDictionary<string, string>? xcxSecrets = null) => new()
    {
        Type = types ?? new Dictionary<string, SocialLoginConfig>(StringComparer.OrdinalIgnoreCase),
        XcxSecrets = xcxSecrets ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    };

    private static SocialLoginConfig Config(string clientId, string authorizationUrl,
        string? tokenUrl = null, string? userInfoUrl = null, string? scope = null) => new()
    {
        ClientId = clientId,
        ClientSecret = "secret-" + clientId,
        RedirectUri = "http://localhost/social-callback",
        AuthorizationUrl = authorizationUrl,
        TokenUrl = tokenUrl,
        UserInfoUrl = userInfoUrl,
        Scope = scope
    };

    private static SocialAuthProvider ProviderFor(StubHandler handler, string source, SocialLoginConfig config,
        string? stateValue = null) => CreateProvider(handler,
        OptionsWith(new Dictionary<string, SocialLoginConfig> { [source] = config }),
        stateValue ?? source);

    // ── 标准 OAuth2：gitee ──────────────────────────────────────────

    [Fact]
    public async Task gitee授权码换令牌并映射用户信息()
    {
        var handler = new StubHandler(
            Json("""{"access_token":"AT1","token_type":"bearer","expires_in":86400,"refresh_token":"RT1","scope":"user_info"}"""),
            Json("""{"id":12345,"login":"lionli","name":"Lion Li","avatar_url":"https://gitee.com/avatar.png","email":"lion@example.com"}"""));
        var provider = ProviderFor(handler, "gitee", Config("client-gitee", "https://gitee.com/oauth/authorize"));

        var user = await provider.AuthenticateAsync("gitee", "CODE1", "state_ok", CancellationToken.None);

        Assert.Equal("gitee", user.Source);
        Assert.Equal("12345", user.Uuid);                      // 数字 id → 字符串
        Assert.Equal("lionli", user.UserName);
        Assert.Equal("Lion Li", user.NickName);
        Assert.Equal("https://gitee.com/avatar.png", user.Avatar);
        Assert.Equal("lion@example.com", user.Email);
        Assert.Equal("AT1", user.AccessToken);
        Assert.Equal("RT1", user.RefreshToken);
        Assert.Equal(86400, user.ExpireIn);

        // 1) 令牌：POST 表单携带 code/client_id/client_secret/redirect_uri/grant_type
        Assert.Equal(2, handler.Requests.Count);
        var token = handler.Requests[0];
        Assert.Equal(HttpMethod.Post, token.Method);
        Assert.Equal("https://gitee.com/oauth/token", token.Url);
        Assert.Contains("code=CODE1", token.Body);
        Assert.Contains("client_id=client-gitee", token.Body);
        Assert.Contains("client_secret=secret-client-gitee", token.Body);
        Assert.Contains("redirect_uri=", token.Body);
        Assert.Contains("grant_type=authorization_code", token.Body);

        // 2) 用户信息：GET query access_token
        var userInfo = handler.Requests[1];
        Assert.Equal(HttpMethod.Get, userInfo.Method);
        Assert.StartsWith("https://gitee.com/api/v5/user?", userInfo.Url);
        Assert.Contains("access_token=AT1", userInfo.Url);
    }

    [Fact]
    public async Task github令牌端点带Accept头且用户信息走Bearer头()
    {
        var handler = new StubHandler(
            Json("""{"access_token":"GHAT","scope":"read:user","token_type":"bearer"}"""),
            Json("""{"id":67890,"login":"octocat","name":"Octo Cat","avatar_url":"https://avatars.githubusercontent.com/u/67890","email":"octo@github.com"}"""));
        var provider = ProviderFor(handler, "github", Config("client-gh", "https://github.com/login/oauth/authorize"));

        var user = await provider.AuthenticateAsync("github", "GHCODE", "state_ok", CancellationToken.None);

        Assert.Equal("67890", user.Uuid);
        Assert.Equal("octocat", user.UserName);
        Assert.Equal("read:user", user.Scope);

        // 令牌请求带 Accept: application/json
        Assert.Contains("application/json", handler.Requests[0].Headers["Accept"]);
        // 用户信息走 Bearer 头 + User-Agent
        Assert.Equal("Bearer GHAT", handler.Requests[1].Headers["Authorization"]);
        Assert.Contains("MudAdmin", handler.Requests[1].Headers["User-Agent"]);
    }

    // ── 微信网页授权：GET 令牌 + openid/unionid ─────────────────────

    [Fact]
    public async Task 微信网页授权令牌内含openid与unionid并附加openid拉取用户信息()
    {
        var handler = new StubHandler(
            Json("""{"access_token":"WXAT","expires_in":7200,"refresh_token":"WXRT","openid":"OPENID_1","scope":"snsapi_login","unionid":"UNION_1"}"""),
            Json("""{"openid":"OPENID_1","nickname":"微信昵称","sex":1,"headimgurl":"https://wx.qlogo.cn/hd.png","unionid":"UNION_1"}"""));
        var provider = ProviderFor(handler, "wechat_open",
            Config("wx-app-1", "https://open.weixin.qq.com/connect/qrconnect", scope: "snsapi_login"));

        var user = await provider.AuthenticateAsync("wechat_open", "WXCODE", "state_ok", CancellationToken.None);

        Assert.Equal("OPENID_1", user.Uuid);
        Assert.Equal("OPENID_1", user.OpenId);
        Assert.Equal("UNION_1", user.UnionId);
        Assert.Equal("微信昵称", user.NickName);
        Assert.Equal("https://wx.qlogo.cn/hd.png", user.Avatar);

        // 令牌：GET query 参数为 appid/secret（非 client_id/client_secret）
        var tokenUrl = handler.Requests[0].Url;
        Assert.StartsWith("https://api.weixin.qq.com/sns/oauth2/access_token?", tokenUrl);
        Assert.Contains("appid=wx-app-1", tokenUrl);
        Assert.Contains("secret=secret-wx-app-1", tokenUrl);
        Assert.Contains("code=WXCODE", tokenUrl);
        Assert.Contains("grant_type=authorization_code", tokenUrl);

        // 用户信息：额外 query openid + lang
        var userInfoUrl = handler.Requests[1].Url;
        Assert.Contains("openid=OPENID_1", userInfoUrl);
        Assert.Contains("lang=zh_CN", userInfoUrl);
        Assert.Contains("access_token=WXAT", userInfoUrl);
    }

    // ── QQ：表单键值对令牌 + JSONP openid ───────────────────────────

    [Fact]
    public async Task QQ令牌表单响应用JSONP拉取openid后映射用户()
    {
        var handler = new StubHandler(
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("access_token=QQAT&expires_in=7776000&refresh_token=QQRT")
            },
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""callback( {"client_id":"client-qq","openid":"QQ_OPENID"} );""")
            },
            Json("""{"ret":0,"msg":"","nickname":"QQ昵称","figureurl_qq_2":"https://q.qlogo.cn/qq/2.png","figureurl_qq_1":"https://q.qlogo.cn/qq/1.png"}"""));
        var provider = ProviderFor(handler, "qq", Config("client-qq", "https://graph.qq.com/oauth2.0/authorize"));

        var user = await provider.AuthenticateAsync("qq", "QQCODE", "state_ok", CancellationToken.None);

        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal("QQ_OPENID", user.Uuid);
        Assert.Equal("QQ_OPENID", user.OpenId);
        Assert.Equal("QQ昵称", user.NickName);
        Assert.Equal("https://q.qlogo.cn/qq/2.png", user.Avatar);   // 候选字段按序取首个非空

        // openid 拉取：GET 令牌端点后 JSONP 端点（access_token query）
        Assert.Contains("https://graph.qq.com/oauth2.0/me?", handler.Requests[1].Url);
        // 用户信息：oauth_consumer_key=clientId + openid 占位符已替换
        var userInfoUrl = handler.Requests[2].Url;
        Assert.Contains("oauth_consumer_key=client-qq", userInfoUrl);
        Assert.Contains("openid=QQ_OPENID", userInfoUrl);
        Assert.Contains("access_token=QQAT", userInfoUrl);
    }

    // ── 微博：令牌 uid 回填用户信息 ─────────────────────────────────

    [Fact]
    public async Task 微博令牌uid回填用户信息参数()
    {
        var handler = new StubHandler(
            Json("""{"access_token":"WBAT","expires_in":86400,"remind_in":0,"uid":"1234567890"}"""),
            Json("""{"id":1234567890,"screen_name":"微博昵称","avatar_hd":"https://wx2.sinaimg.cn/hd.jpg","email":"wb@example.com"}"""));
        var provider = ProviderFor(handler, "weibo", Config("client-wb", "https://api.weibo.com/oauth2/authorize"));

        var user = await provider.AuthenticateAsync("weibo", "WBCODE", "state_ok", CancellationToken.None);

        Assert.Equal("1234567890", user.Uuid);
        Assert.Equal("微博昵称", user.NickName);
        Assert.Equal("https://wx2.sinaimg.cn/hd.jpg", user.Avatar);
        Assert.Contains("uid=1234567890", handler.Requests[1].Url);
    }

    // ── 未收录平台：配置端点走通用标准流程 ─────────────────────────

    [Fact]
    public async Task 配置端点的未收录平台走通用标准流程()
    {
        var handler = new StubHandler(
            Json("""{"access_token":"CUSTOM_AT","expires_in":3600}"""),
            Json("""{"uuid":"U-1","username":"custom-user","nickname":"自定义昵称","avatar_url":"https://c/avatar.png","email":"c@example.com"}"""));
        var provider = ProviderFor(handler, "myplatform",
            Config("client-c", "https://example.com/authorize",
                tokenUrl: "https://example.com/token", userInfoUrl: "https://example.com/user"));

        var user = await provider.AuthenticateAsync("myplatform", "CCODE", "state_ok", CancellationToken.None);

        Assert.Equal("U-1", user.Uuid);
        Assert.Equal("custom-user", user.UserName);
        Assert.Equal("自定义昵称", user.NickName);
        Assert.Equal("c@example.com", user.Email);
    }

    [Fact]
    public async Task 未收录平台未配置端点拒绝握手()
    {
        var handler = new StubHandler();
        var provider = ProviderFor(handler, "weird", Config("c", "https://example.com/authorize"));

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await provider.AuthenticateAsync("weird", "CC", "state_ok", CancellationToken.None));

        Assert.Contains("尚未接入", ex.Message);
        Assert.Empty(handler.Requests);
    }

    // ── 异常分支 ────────────────────────────────────────────────────

    [Fact]
    public async Task state校验失败拒绝登录且不发出站请求()
    {
        var handler = new StubHandler(
            Json("""{"access_token":"AT"}"""),
            Json("""{"id":1,"name":"n"}"""));
        var provider = CreateProvider(handler,
            OptionsWith(new Dictionary<string, SocialLoginConfig> { ["gitee"] = Config("c", "https://gitee.com/oauth/authorize") }),
            stateValue: null);

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await provider.AuthenticateAsync("gitee", "C", "bad_state", CancellationToken.None));

        Assert.Contains("状态校验失败", ex.Message);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task 令牌交换HTTP失败抛出平台错误()
    {
        var handler = new StubHandler(new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent("invalid_client")
        });
        var provider = ProviderFor(handler, "gitee", Config("client-gitee", "https://gitee.com/oauth/authorize"));

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await provider.AuthenticateAsync("gitee", "C", "state_ok", CancellationToken.None));

        Assert.Contains("令牌交换失败（HTTP 401）", ex.Message);
    }

    [Fact]
    public async Task 平台errcode错误透出微信返回文案()
    {
        var handler = new StubHandler(Json("""{"errcode":40029,"errmsg":"invalid code"}"""));
        var provider = ProviderFor(handler, "wechat_open", Config("a", "https://open.weixin.qq.com/connect/qrconnect"));

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await provider.AuthenticateAsync("wechat_open", "BAD", "state_ok", CancellationToken.None));

        Assert.Contains("errcode=40029", ex.Message);
        Assert.Contains("invalid code", ex.Message);
    }

    // ── 微信小程序 jscode2session ───────────────────────────────────

    [Fact]
    public async Task 小程序凭证校验成功映射openid与unionid()
    {
        var handler = new StubHandler(
            Json("""{"openid":"MINI_OPENID","session_key":"SK","unionid":"MINI_UNION"}"""));
        var provider = CreateProvider(handler,
            OptionsWith(xcxSecrets: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["wx-app-mini"] = "wx-secret-mini"
            }), stateValue: "xcx");

        var user = await provider.AuthenticateWechatMiniProgramAsync("wx-app-mini", "MINI_CODE", CancellationToken.None);

        Assert.Equal("xcx", user.Source);
        Assert.Equal("MINI_OPENID", user.Uuid);
        Assert.Equal("MINI_OPENID", user.OpenId);
        Assert.Equal("MINI_UNION", user.UnionId);

        var url = handler.Requests[0].Url;
        Assert.StartsWith("https://api.weixin.qq.com/sns/jscode2session?", url);
        Assert.Contains("appid=wx-app-mini", url);
        Assert.Contains("secret=wx-secret-mini", url);
        Assert.Contains("js_code=MINI_CODE", url);
        Assert.Contains("grant_type=authorization_code", url);
    }

    [Fact]
    public async Task 小程序未配置密钥拒绝()
    {
        var provider = CreateProvider(new StubHandler(), OptionsWith());

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await provider.AuthenticateWechatMiniProgramAsync("wx-unknown", "C", CancellationToken.None));

        Assert.Contains("未配置密钥", ex.Message);
    }

    [Fact]
    public async Task 小程序平台errcode失败透出错误()
    {
        var handler = new StubHandler(Json("""{"errcode":40029,"errmsg":"invalid code"}"""));
        var provider = CreateProvider(handler,
            OptionsWith(xcxSecrets: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["wx-app-mini"] = "wx-secret-mini"
            }), stateValue: "xcx");

        var ex = await Assert.ThrowsAsync<ServiceException>(async () =>
            await provider.AuthenticateWechatMiniProgramAsync("wx-app-mini", "BAD", CancellationToken.None));

        Assert.Contains("errcode=40029", ex.Message);
    }

    // ── 授权地址拼接 ────────────────────────────────────────────────

    [Fact]
    public void 微信平台授权地址使用appid参数()
    {
        var provider = ProviderFor(new StubHandler(), "wechat_open",
            Config("wx-app-1", "https://open.weixin.qq.com/connect/qrconnect", scope: "snsapi_login"));

        var url = provider.GetAuthorizeUrl("wechat_open", "STATE");

        Assert.Contains("appid=wx-app-1", url);
        Assert.DoesNotContain("client_id=", url);
        Assert.Contains("scope=snsapi_login", url);
        Assert.Contains("state=STATE", url);
    }

    // ── 企业身份平台委派（飞书/企微/钉钉，凭据取自 org_sync_source） ──

    [Fact]
    public async Task 命中同步源时授权地址委派企业实现()
    {
        var handler = new StubHandler();
        var authenticator = Substitute.For<IEnterpriseIdentityAuthenticator>();
        authenticator.CanHandle("feishu").Returns(true);
        authenticator.BuildAuthorizeUrl("feishu:12", "STATE", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult("https://open.feishu.cn/open-apis/authen/v1/authorize?app_id=cli"));
        var provider = EnterpriseProvider(handler, authenticator, ResolvedConnection());

        var url = await provider.GetEnterpriseAuthorizeUrlAsync("feishu:12", "STATE", CancellationToken.None);

        Assert.Equal("https://open.feishu.cn/open-apis/authen/v1/authorize?app_id=cli", url);
        // 授权地址构建完全交给模块实现，通用 OAuth2 客户端不参与
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task 未配置同步源时企业授权地址为空并回退内置目录()
    {
        var handler = new StubHandler();
        var authenticator = Substitute.For<IEnterpriseIdentityAuthenticator>();
        authenticator.CanHandle("feishu").Returns(true);
        var provider = EnterpriseProvider(handler, authenticator, null);
        // 回退目标：justauth.type.feishu 配置的授权地址
        var fallback = ProviderFor(handler, "feishu", Config("cli-fallback", "https://example.com/authorize"));

        var enterpriseUrl = await provider.GetEnterpriseAuthorizeUrlAsync("feishu", "STATE", CancellationToken.None);

        Assert.Null(enterpriseUrl);
        Assert.StartsWith("https://example.com/authorize?", fallback.GetAuthorizeUrl("feishu", "STATE"));
        await authenticator.DidNotReceive().BuildAuthorizeUrl(Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task 命中同步源时换码走企业身份且外部键与绑定一致()
    {
        var handler = new StubHandler();
        var authenticator = Substitute.For<IEnterpriseIdentityAuthenticator>();
        authenticator.CanHandle("feishu").Returns(true);
        authenticator.ExchangeAsync("feishu:12", "CODE", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new EnterpriseIdentity(
                Source: "feishu:12",
                ExternalUserId: "u-1001",
                UnionId: "on_1",
                UserName: "u-1001",
                NickName: "三",
                Email: "zhangsan@example.com",
                Mobile: "13800000001",
                Avatar: "https://example.com/a.png")));
        var provider = EnterpriseProvider(handler, authenticator, ResolvedConnection(), stateValue: "feishu:12");

        var user = await provider.AuthenticateAsync("feishu:12", "CODE", "feishu:12", CancellationToken.None);

        // Uuid 即 sys_social.auth_id 的拼接后缀，必须与同步 binding.external_id 同源同值
        Assert.Equal("u-1001", user.Uuid);
        Assert.Equal("feishu:12", user.Source);
        Assert.Equal("on_1", user.UnionId);
        Assert.Equal("三", user.NickName);
        Assert.Empty(handler.Requests);
    }

    /// <summary>构造带企业实现的提供方；connection 为 null 表示同步源未命中。</summary>
    private static SocialAuthProvider EnterpriseProvider(StubHandler handler,
        IEnterpriseIdentityAuthenticator authenticator, OrgSyncSourceConnection? connection,
        string? stateValue = null)
    {
        var cache = Substitute.For<ICacheStore>();
        cache.GetAsync<string>(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => stateValue is null ? null : stateValue);
        cache.RemoveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);

        var connector = Substitute.For<IOrgSyncSourceConnector>();
        connector.ResolveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(connection));

        return new SocialAuthProvider(Options.Create(OptionsWith()), cache,
            new StubHttpClientFactory(handler), [authenticator], connector);
    }

    private static OrgSyncSourceConnection ResolvedConnection() => new(
        SourceId: 12,
        Provider: "feishu",
        AppKey: "cli_test",
        CorpId: null,
        AgentId: null,
        AppSecret: "secret_test",
        RedirectUri: "https://admin.example.com/social-callback");
}