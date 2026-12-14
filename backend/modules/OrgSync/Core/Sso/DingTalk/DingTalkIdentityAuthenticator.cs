using System.Net.Http.Json;

using MudAdmin.Api.Contracts.OrgSync;
using MudAdmin.Modules.OrgSync.Providers.DingTalk;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.OrgSync.Sso.DingTalk;

/// <summary>
/// 钉钉企业身份认证：OAuth2 授权码换 userAccessToken，再拉取当前用户资料。
/// 外部键采用 unionId（跨应用稳定，与通讯录 Provider 同源），缺失回退 openId；
/// 密钥只经连接参数内存传递，不落日志。
/// </summary>
public sealed class DingTalkIdentityAuthenticator(
    IOrgSyncSourceConnector connector,
    IHttpClientFactory httpClientFactory) : IEnterpriseIdentityAuthenticator
{
    /// <summary>Provider 编码（与同步 Provider 一致）</summary>
    public const string Code = DingTalkOrgSyncProvider.Code;

    private const string AuthorizeUrl = "https://login.dingtalk.com/oauth2/auth";
    private const string BaseUrl = "https://oapi.dingtalk.com";

    private readonly HttpClient _httpClient = httpClientFactory.CreateClient(DingTalkOrgSyncProvider.HttpClientName);

    public bool CanHandle(string provider)
        => string.Equals(provider, Code, StringComparison.OrdinalIgnoreCase);

    public async Task<string> BuildAuthorizeUrl(string source, string state, CancellationToken ct = default)
    {
        var connection = await EnterpriseIdentitySupport.RequireConnectionAsync(connector, source, ct);
        EnterpriseIdentitySupport.EnsureRedirectUri(connection);

        var query = EnterpriseIdentitySupport.BuildQuery(
        [
            new KeyValuePair<string, string?>("client_id", connection.AppKey),
            new KeyValuePair<string, string?>("response_type", "code"),
            new KeyValuePair<string, string?>("scope", "openid"),
            new KeyValuePair<string, string?>("redirect_uri", connection.RedirectUri),
            new KeyValuePair<string, string?>("state", state),
            new KeyValuePair<string, string?>("prompt", "consent")
        ]);
        return $"{AuthorizeUrl}?{query}";
    }

    public async Task<EnterpriseIdentity> ExchangeAsync(string source, string code, CancellationToken ct = default)
    {
        var connection = await EnterpriseIdentitySupport.RequireConnectionAsync(connector, source, ct);

        using var tokenResponse = await _httpClient.PostAsJsonAsync($"{BaseUrl}/v1.0/oauth2/userAccessToken",
        new
        {
            clientId = connection.AppKey,
            clientSecret = connection.AppSecret,
            code,
            grantType = "authorization_code"
        }, ct);
        var token = await EnterpriseIdentitySupport.ReadJsonBodyAsync(tokenResponse, "钉钉换取用户访问令牌", ct);
        EnterpriseIdentitySupport.EnsureSuccess(token, "钉钉换取用户访问令牌", "errcode", "errmsg");
        if (!tokenResponse.IsSuccessStatusCode)
        {
            throw new ServiceException($"钉钉换取用户访问令牌失败：HTTP {(int)tokenResponse.StatusCode}");
        }

        var accessToken = EnterpriseIdentitySupport.GetString(token, "accessToken");
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            throw new ServiceException("钉钉换取用户访问令牌响应缺少 accessToken");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{BaseUrl}/v1.0/contact/users/me");
        request.Headers.Add("x-acs-dingtalk-access-token", accessToken);
        using var userInfoResponse = await _httpClient.SendAsync(request, ct);
        var userInfo = await EnterpriseIdentitySupport.ReadJsonAsync(userInfoResponse, "拉取钉钉用户资料", ct);
        EnterpriseIdentitySupport.EnsureSuccess(userInfo, "拉取钉钉用户资料", "errcode", "errmsg");

        var externalUserId = EnterpriseIdentitySupport.FirstNonEmpty(
            EnterpriseIdentitySupport.GetString(userInfo, "unionId"),
            EnterpriseIdentitySupport.GetString(userInfo, "openId"));
        if (string.IsNullOrWhiteSpace(externalUserId))
        {
            throw new ServiceException("拉取钉钉用户资料响应缺少 unionId/openId");
        }

        return new EnterpriseIdentity(
            Source: source.Trim(),
            ExternalUserId: externalUserId,
            UnionId: EnterpriseIdentitySupport.GetString(userInfo, "unionId"),
            UserName: externalUserId,
            NickName: EnterpriseIdentitySupport.FirstNonEmpty(
                EnterpriseIdentitySupport.GetString(userInfo, "nick"),
                EnterpriseIdentitySupport.GetString(userInfo, "nickName")),
            Email: EnterpriseIdentitySupport.GetString(userInfo, "email"),
            Mobile: EnterpriseIdentitySupport.GetString(userInfo, "mobile"),
            Avatar: EnterpriseIdentitySupport.GetString(userInfo, "avatarUrl"));
    }
}
