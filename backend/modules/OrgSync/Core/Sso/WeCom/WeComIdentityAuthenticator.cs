using MudAdmin.Api.Contracts.OrgSync;
using MudAdmin.Modules.OrgSync.Providers.WeCom;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.OrgSync.Sso.WeCom;

/// <summary>
/// 企业微信企业身份认证：CorpApp 网页授权码 → 应用 access_token → auth/getuserinfo 拿 userid → user/get 补资料。
/// 外部键采用 userid（与通讯录 Provider 同源）；agentid 官方可选，缺失不影响授权码换取。
/// </summary>
public sealed class WeComIdentityAuthenticator(
    IOrgSyncSourceConnector connector,
    IHttpClientFactory httpClientFactory) : IEnterpriseIdentityAuthenticator
{
    /// <summary>Provider 编码（与同步 Provider 一致）</summary>
    public const string Code = WeComOrgSyncProvider.Code;

    private const string AuthorizeUrl = "https://login.work.weixin.qq.com/wwlogin/sso/login";
    private const string BaseUrl = "https://qyapi.weixin.qq.com/cgi-bin";

    private readonly HttpClient _httpClient = httpClientFactory.CreateClient(WeComOrgSyncProvider.HttpClientName);

    public bool CanHandle(string provider)
        => string.Equals(provider, Code, StringComparison.OrdinalIgnoreCase);

    public async Task<string> BuildAuthorizeUrl(string source, string state, CancellationToken ct = default)
    {
        var connection = await EnterpriseIdentitySupport.RequireConnectionAsync(connector, source, ct);
        EnterpriseIdentitySupport.EnsureRedirectUri(connection);

        // appid 即企业 CorpID；agentid 为空时省略（官方标注可选）
        var pairs = new List<KeyValuePair<string, string?>>
        {
            new("login_type", "CorpApp"),
            new("appid", connection.CorpId ?? connection.AppKey),
            new("redirect_uri", connection.RedirectUri),
            new("state", state)
        };
        if (!string.IsNullOrWhiteSpace(connection.AgentId))
        {
            pairs.Add(new KeyValuePair<string, string?>("agentid", connection.AgentId));
        }

        return $"{AuthorizeUrl}?{EnterpriseIdentitySupport.BuildQuery(pairs)}";
    }

    public async Task<EnterpriseIdentity> ExchangeAsync(string source, string code, CancellationToken ct = default)
    {
        var connection = await EnterpriseIdentitySupport.RequireConnectionAsync(connector, source, ct);
        var token = await GetAccessTokenAsync(connection, ct);

        var userInfoUrl = $"{BaseUrl}/auth/getuserinfo?access_token={Uri.EscapeDataString(token)}" +
                          $"&code={Uri.EscapeDataString(code)}";
        using var infoResponse = await _httpClient.GetAsync(userInfoUrl, ct);
        var info = await EnterpriseIdentitySupport.ReadJsonAsync(infoResponse, "企业微信换取用户身份", ct);
        EnterpriseIdentitySupport.EnsureSuccess(info, "企业微信换取用户身份", "errcode", "errmsg");

        var userId = EnterpriseIdentitySupport.GetString(info, "userid");
        if (string.IsNullOrWhiteSpace(userId))
        {
            throw new ServiceException("企业微信换取用户身份响应缺少 userid");
        }

        var detailUrl = $"{BaseUrl}/user/get?access_token={Uri.EscapeDataString(token)}" +
                        $"&userid={Uri.EscapeDataString(userId)}";
        using var detailResponse = await _httpClient.GetAsync(detailUrl, ct);
        var detail = await EnterpriseIdentitySupport.ReadJsonAsync(detailResponse, "拉取企业微信用户资料", ct);
        EnterpriseIdentitySupport.EnsureSuccess(detail, "拉取企业微信用户资料", "errcode", "errmsg");

        return new EnterpriseIdentity(
            Source: source.Trim(),
            ExternalUserId: userId,
            UnionId: null,
            UserName: userId,
            NickName: EnterpriseIdentitySupport.FirstNonEmpty(
                EnterpriseIdentitySupport.GetString(detail, "name"),
                EnterpriseIdentitySupport.GetString(detail, "alias")),
            Email: EnterpriseIdentitySupport.GetString(detail, "email"),
            Mobile: EnterpriseIdentitySupport.GetString(detail, "mobile"),
            Avatar: EnterpriseIdentitySupport.GetString(detail, "avatar"));
    }

    /// <summary>应用 access_token：corpid + corpsecret（企微凭据即企业维度，appId 即 corpid）。</summary>
    private async Task<string> GetAccessTokenAsync(OrgSyncSourceConnection connection, CancellationToken ct)
    {
        var url = $"{BaseUrl}/gettoken?corpid={Uri.EscapeDataString(connection.CorpId ?? connection.AppKey)}" +
                  $"&corpsecret={Uri.EscapeDataString(connection.AppSecret)}";
        using var response = await _httpClient.GetAsync(url, ct);
        var json = await EnterpriseIdentitySupport.ReadJsonAsync(response, "获取企业微信应用访问令牌", ct);
        EnterpriseIdentitySupport.EnsureSuccess(json, "获取企业微信应用访问令牌", "errcode", "errmsg");

        var token = EnterpriseIdentitySupport.GetString(json, "access_token");
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ServiceException("获取企业微信应用访问令牌响应缺少 access_token");
        }

        return token;
    }
}
