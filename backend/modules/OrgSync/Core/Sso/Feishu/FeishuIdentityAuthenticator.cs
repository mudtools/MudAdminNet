using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

using MudAdmin.Api.Contracts.OrgSync;
using MudAdmin.Modules.OrgSync.Providers.Feishu;
using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.Modules.OrgSync.Sso.Feishu;

/// <summary>
/// 飞书企业身份认证：网页授权码换 user_access_token 后拉取用户信息。
/// 外部键与通讯录 Provider 同源——优先 user_id（租户内跨应用稳定），缺失回退 open_id；
/// 密钥只经连接参数内存传递，不落日志。
/// </summary>
public sealed class FeishuIdentityAuthenticator(
    IOrgSyncSourceConnector connector,
    IHttpClientFactory httpClientFactory) : IEnterpriseIdentityAuthenticator
{
    /// <summary>Provider 编码（与同步 Provider 一致）</summary>
    public const string Code = FeishuOrgSyncProvider.Code;

    private const string AuthorizeUrl = "https://open.feishu.cn/open-apis/authen/v1/authorize";
    private const string TokenUrl = "https://open.feishu.cn/open-apis/authen/v2/oauth/token";
    private const string UserInfoUrl = "https://open.feishu.cn/open-apis/authen/v1/user_info";

    private readonly HttpClient _httpClient = httpClientFactory.CreateClient(FeishuOrgSyncProvider.HttpClientName);

    public bool CanHandle(string provider)
        => string.Equals(provider, Code, StringComparison.OrdinalIgnoreCase);

    public async Task<string> BuildAuthorizeUrl(string source, string state, CancellationToken ct = default)
    {
        var connection = await EnterpriseIdentitySupport.RequireConnectionAsync(connector, source, ct);
        EnterpriseIdentitySupport.EnsureRedirectUri(connection);

        var query = EnterpriseIdentitySupport.BuildQuery(
        [
            new KeyValuePair<string, string?>("app_id", connection.AppKey),
            new KeyValuePair<string, string?>("redirect_uri", connection.RedirectUri),
            new KeyValuePair<string, string?>("state", state)
        ]);
        return $"{AuthorizeUrl}?{query}";
    }

    public async Task<EnterpriseIdentity> ExchangeAsync(string source, string code, CancellationToken ct = default)
    {
        var connection = await EnterpriseIdentitySupport.RequireConnectionAsync(connector, source, ct);

        using var tokenResponse = await _httpClient.PostAsJsonAsync(TokenUrl, new
        {
            grant_type = "authorization_code",
            client_id = connection.AppKey,
            client_secret = connection.AppSecret,
            code,
            redirect_uri = connection.RedirectUri
        }, ct);
        var token = await EnterpriseIdentitySupport.ReadJsonAsync(tokenResponse, "飞书换取用户授权令牌", ct);
        EnterpriseIdentitySupport.EnsureSuccess(token, "飞书换取用户授权令牌", "code", "msg");

        var accessToken = token.TryGetProperty("data", out var data)
            ? EnterpriseIdentitySupport.GetString(data, "access_token")
            : null;
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            throw new ServiceException("飞书换取用户授权令牌响应缺少 access_token");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, UserInfoUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var userInfoResponse = await _httpClient.SendAsync(request, ct);
        var userInfo = await EnterpriseIdentitySupport.ReadJsonAsync(userInfoResponse, "拉取飞书用户信息", ct);
        EnterpriseIdentitySupport.EnsureSuccess(userInfo, "拉取飞书用户信息", "code", "msg");

        if (!userInfo.TryGetProperty("data", out var payload))
        {
            throw new ServiceException("拉取飞书用户信息响应缺少数据体");
        }

        // 官方响应为扁平结构；个别版本带 user 子对象，这里两者兼容
        var user = payload.ValueKind == JsonValueKind.Object &&
                   payload.TryGetProperty("user", out var nested) && nested.ValueKind == JsonValueKind.Object
            ? nested
            : payload;

        var externalUserId = EnterpriseIdentitySupport.FirstNonEmpty(
            EnterpriseIdentitySupport.GetString(user, "user_id"),
            EnterpriseIdentitySupport.GetString(user, "open_id"));
        if (string.IsNullOrWhiteSpace(externalUserId))
        {
            throw new ServiceException("拉取飞书用户信息响应缺少 user_id/open_id");
        }

        return new EnterpriseIdentity(
            Source: source.Trim(),
            ExternalUserId: externalUserId,
            UnionId: EnterpriseIdentitySupport.GetString(user, "union_id"),
            UserName: EnterpriseIdentitySupport.GetString(user, "user_id"),
            NickName: EnterpriseIdentitySupport.FirstNonEmpty(
                EnterpriseIdentitySupport.GetString(user, "nickname"),
                EnterpriseIdentitySupport.GetString(user, "name")),
            Email: EnterpriseIdentitySupport.FirstNonEmpty(
                EnterpriseIdentitySupport.GetString(user, "email"),
                EnterpriseIdentitySupport.GetString(user, "enterprise_email")),
            Mobile: EnterpriseIdentitySupport.GetString(user, "mobile"),
            Avatar: EnterpriseIdentitySupport.GetString(user, "avatar_url"));
    }
}
