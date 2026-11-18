using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;

using RuoYi.Api.Contracts.Auth;
using RuoYi.SharedKernel.Exceptions;

namespace RuoYi.Infrastructure.Social.OAuth2;

/// <summary>
/// 授权码（authorization_code）OAuth2 握手执行器：
/// 1) 令牌交换（POST 表单或 GET 查询；响应 JSON 或表单键值对）→ OAuth2Token；
/// 2) （可选）openid 拉取（QQ JSONP 端点，剥离 callback(...) 包装）；
/// 3) 用户信息拉取（Query access_token 或 Bearer 头，叠加静态/占位查询）；
/// 4) 按平台字段映射组装 SocialAuthUser（uuid = 平台唯一 id，AuthId 由调用方拼接）。
/// 错误语义：令牌/用户信息响应含平台错误码（errcode/error/ret）或 HTTP 非 2xx → ServiceException，
/// 消息携带平台返回文案，不静默降级（对应源 JustAuth login 失败抛 AuthException）。
/// </summary>
internal static class OAuth2Flow
{
    public static async Task<SocialAuthUser> AuthenticateAsync(
        OAuth2Profile profile, SocialLoginConfig config, string code, HttpClient http, CancellationToken ct)
    {
        var serverUrl = ResolveServerUrl(profile, config);
        var token = await ExchangeTokenAsync(profile, config, code, serverUrl, http, ct);

        // 令牌响应无 openid 的 JSONP 平台（QQ）：单独拉取
        var openid = token.OpenId;
        if (profile.OpenIdJsonpUrlTemplate is { } jsonpUrl && string.IsNullOrEmpty(openid))
        {
            openid = await FetchJsonpOpenIdAsync(profile, config, token.AccessToken, serverUrl, http, ct);
        }

        var userInfo = await FetchUserInfoAsync(profile, config, token, openid, serverUrl, http, ct);
        return MapUserInfo(profile, config, token, openid, userInfo);
    }

    // ── 1) 令牌交换 ────────────────────────────────────────────────

    private static async Task<OAuth2Token> ExchangeTokenAsync(OAuth2Profile profile, SocialLoginConfig config,
        string code, string serverUrl, HttpClient http, CancellationToken ct)
    {
        var url = ResolveUrl(profile.TokenUrlTemplate, serverUrl);
        var form = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in profile.TokenExtraParams)
        {
            form[key] = value;
        }
        form[profile.TokenClientIdParam] = config.ClientId ?? string.Empty;
        form[profile.TokenClientSecretParam] = config.ClientSecret ?? string.Empty;
        form["code"] = code;
        if (profile.IncludeRedirectUriInToken)
        {
            form["redirect_uri"] = config.RedirectUri ?? string.Empty;
        }

        HttpResponseMessage resp;
        if (profile.TokenMethod == HttpMethod.Get)
        {
            using var getReq = new HttpRequestMessage(HttpMethod.Get, WithQuery(url, form));
            ApplyTokenAcceptHeader(getReq, profile);
            resp = await http.SendAsync(getReq, ct);
        }
        else
        {
            using var postReq = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new FormUrlEncodedContent(form)
            };
            ApplyTokenAcceptHeader(postReq, profile);
            resp = await http.SendAsync(postReq, ct);
        }

        var body = await resp.Content.ReadAsStringAsync(ct);
        await EnsureSuccessAsync(resp, body, "令牌交换", ct);

        if (profile.TokenResponseStyle == TokenResponseStyle.FormEncoded)
        {
            var kv = ParseFormEncoded(body);
            return new OAuth2Token(
                RequireValue(kv, profile.AccessTokenField, "令牌交换"),
                GetValue(kv, "refresh_token"),
                ParseNullableInt(GetValue(kv, "expires_in")),
                GetValue(kv, "token_type"),
                GetValue(kv, "scope"),
                null, null, null);
        }

        var node = ParseJson(body, "令牌交换");
        ThrowIfPlatformError(node, body);
        var accessToken = GetString(node, profile.AccessTokenField);
        if (string.IsNullOrEmpty(accessToken))
        {
            throw new ServiceException("第三方登录令牌交换失败：响应缺少 access_token");
        }
        return new OAuth2Token(
            accessToken,
            GetString(node, "refresh_token"),
            ParseNullableInt(GetString(node, "expires_in")),
            GetString(node, "token_type"),
            GetString(node, "scope"),
            GetString(node, profile.OpenIdFieldInToken),
            GetString(node, profile.UnionIdFieldInToken),
            GetString(node, profile.UidFieldInToken));
    }

    // ── 2) openid 拉取（QQ JSONP）──────────────────────────────────

    private static async Task<string> FetchJsonpOpenIdAsync(OAuth2Profile profile, SocialLoginConfig config,
        string accessToken, string serverUrl, HttpClient http, CancellationToken ct)
    {
        var url = WithQuery(ResolveUrl(profile.OpenIdJsonpUrlTemplate!, serverUrl),
            new Dictionary<string, string> { [profile.AccessTokenField] = accessToken });
        var body = await http.GetStringAsync(url, ct);

        // JSONP：callback( {...} ); → 剥离前后缀
        var start = body.IndexOf('(');
        var end = body.LastIndexOf(')');
        var json = start >= 0 && end > start ? body[(start + 1)..end] : body;

        var node = ParseJson(json, "openid 拉取");
        ThrowIfPlatformError(node, body);
        var openid = GetString(node, "openid");
        if (string.IsNullOrEmpty(openid))
        {
            throw new ServiceException("第三方登录失败：未获取到 openid");
        }
        return openid;
    }

    // ── 3) 用户信息拉取 ────────────────────────────────────────────

    private static async Task<JsonNode?> FetchUserInfoAsync(OAuth2Profile profile, SocialLoginConfig config,
        OAuth2Token token, string? openid, string serverUrl, HttpClient http, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(profile.UserInfoUrlTemplate))
        {
            throw new ServiceException($"第三方平台 {profile.Source} 未配置用户信息端点（user-info-url）");
        }

        var query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in profile.UserInfoExtraQuery)
        {
            query[key] = FillPlaceholders(value, token.AccessToken, openid, token.Uid, config.ClientId!);
        }

        Uri uri;
        if (profile.UserInfoAuthStyle == UserInfoAuthStyle.BearerHeader)
        {
            uri = WithQuery(ResolveUrl(profile.UserInfoUrlTemplate, serverUrl), query);
        }
        else
        {
            query[profile.AccessTokenField] = token.AccessToken;
            uri = WithQuery(ResolveUrl(profile.UserInfoUrlTemplate, serverUrl), query);
        }

        using var req = new HttpRequestMessage(HttpMethod.Get, uri);
        if (profile.UserInfoAuthStyle == UserInfoAuthStyle.BearerHeader)
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        }
        foreach (var (key, value) in profile.UserInfoHeaders)
        {
            req.Headers.TryAddWithoutValidation(key, value);
        }

        var resp = await http.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        await EnsureSuccessAsync(resp, body, "获取用户信息", ct);

        var node = ParseJson(body, "获取用户信息");
        ThrowIfPlatformError(node, body);
        return node;
    }

    // ── 4) 字段映射 ────────────────────────────────────────────────

    private static SocialAuthUser MapUserInfo(OAuth2Profile profile, SocialLoginConfig config,
        OAuth2Token token, string? openid, JsonNode? userInfo)
    {
        var uuid = GetString(userInfo, profile.UuidField);
        // QQ/微信类平台用户信息无独立 id：回退 openid（令牌或 JSONP 拉取）；微博回退 uid
        uuid ??= openid ?? token.Uid;

        var avatar = profile.AvatarFields
            .Select(field => GetString(userInfo, field))
            .FirstOrDefault(v => !string.IsNullOrEmpty(v));
        if (avatar is not null && profile.AvatarUrlFormat is { } fmt)
        {
            avatar = string.Format(fmt, avatar);
        }

        return new SocialAuthUser
        {
            Source = profile.Source,
            Uuid = uuid ?? throw new ServiceException($"第三方登录失败：未获取到平台唯一 ID（{profile.Source}）"),
            UserName = GetString(userInfo, profile.UserNameField),
            NickName = GetString(userInfo, profile.NickNameField),
            Avatar = avatar,
            Email = GetString(userInfo, profile.EmailField),
            OpenId = profile.OpenIdFieldInUserInfo is { } openIdField ? GetString(userInfo, openIdField) : openid,
            UnionId = profile.UnionIdFieldInUserInfo is { } unionIdField ? GetString(userInfo, unionIdField) : token.UnionId,
            AccessToken = token.AccessToken,
            RefreshToken = token.RefreshToken,
            ExpireIn = token.ExpireIn,
            TokenType = token.TokenType,
            Scope = token.Scope
        };
    }

    // ── 工具 ────────────────────────────────────────────────────────

    private static void ApplyTokenAcceptHeader(HttpRequestMessage request, OAuth2Profile profile)
    {
        if (profile.TokenAcceptJson)
        {
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        }
    }

    private static string ResolveServerUrl(OAuth2Profile profile, SocialLoginConfig config)
    {
        if (!string.IsNullOrEmpty(config.ServerUrl))
        {
            return config.ServerUrl;
        }
        if (profile.DefaultServerUrl is not null)
        {
            return profile.DefaultServerUrl;
        }
        if (profile.TokenUrlTemplate.Contains("{serverUrl}") || profile.UserInfoUrlTemplate?.Contains("{serverUrl}") == true)
        {
            throw new ServiceException($"第三方平台 {profile.Source} 为自托管（server-url 必填）");
        }
        return string.Empty;
    }

    private static string ResolveUrl(string template, string serverUrl) =>
        template.Contains("{serverUrl}") ? template.Replace("{serverUrl}", serverUrl) : template;

    private static Uri WithQuery(string url, IEnumerable<KeyValuePair<string, string>> query)
    {
        var builder = new UriBuilder(url);
        var merged = ParseQuery(builder.Query);
        foreach (var (key, value) in query)
        {
            merged[key] = value;
        }
        builder.Query = string.Join("&", merged.Select(p =>
            $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value)}"));
        return builder.Uri;
    }

    private static Dictionary<string, string> ParseQuery(string? query)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(query))
        {
            return dict;
        }
        foreach (var pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = pair.IndexOf('=');
            if (idx < 0)
            {
                dict[Uri.UnescapeDataString(pair)] = string.Empty;
            }
            else
            {
                dict[Uri.UnescapeDataString(pair[..idx])] = Uri.UnescapeDataString(pair[(idx + 1)..]);
            }
        }
        return dict;
    }

    private static Dictionary<string, string> ParseFormEncoded(string body)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = pair.IndexOf('=');
            if (idx < 0)
            {
                dict[WebUtility.UrlDecode(pair)] = string.Empty;
            }
            else
            {
                dict[WebUtility.UrlDecode(pair[..idx])] = WebUtility.UrlDecode(pair[(idx + 1)..]);
            }
        }
        return dict;
    }

    private static string FillPlaceholders(string value, string token, string? openid, string? uid, string clientId)
    {
        var result = value.Replace("{token}", token, StringComparison.OrdinalIgnoreCase)
            .Replace("{clientId}", clientId, StringComparison.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(openid))
        {
            result = result.Replace("{openid}", openid, StringComparison.OrdinalIgnoreCase);
        }
        if (!string.IsNullOrEmpty(uid))
        {
            result = result.Replace("{uid}", uid, StringComparison.OrdinalIgnoreCase);
        }
        return result;
    }

    private static JsonNode? ParseJson(string body, string stage)
    {
        try
        {
            return JsonNode.Parse(body);
        }
        catch (Exception ex)
        {
            throw new ServiceException($"第三方登录{stage}失败：响应非 JSON（{Truncate(body)}）", ex);
        }
    }

    /// <summary>平台错误码统一检查：errcode（微信）/ error（通用）/ ret（QQ）非成功即抛错</summary>
    private static void ThrowIfPlatformError(JsonNode? node, string body)
    {
        if (node is not JsonObject obj)
        {
            throw new ServiceException($"第三方登录响应解析失败：{Truncate(body)}");
        }
        var errCode = GetString(obj, "errcode");
        var error = GetString(obj, "error");
        var ret = GetString(obj, "ret");
        var msg = GetString(obj, "errmsg")
                  ?? GetString(obj, "error_description")
                  ?? GetString(obj, "message")
                  ?? GetString(obj, "msg");

        if (errCode is not null && errCode != "0")
        {
            throw new ServiceException($"第三方平台返回错误（errcode={errCode}）：{msg}");
        }
        if (ret is not null && ret != "0")
        {
            throw new ServiceException($"第三方平台返回错误：{msg}");
        }
        if (!string.IsNullOrEmpty(error))
        {
            throw new ServiceException($"第三方平台返回错误：{msg ?? error}");
        }
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage resp, string body, string stage,
        CancellationToken ct)
    {
        if (resp.IsSuccessStatusCode)
        {
            return;
        }
        throw new ServiceException($"第三方登录{stage}失败（HTTP {(int)resp.StatusCode}）：{Truncate(body)}");
    }

    private static string Truncate(string value) => value.Length > 300 ? value[..300] : value;

    private static string? GetString(JsonNode? node, string? path)
    {
        if (node is null || string.IsNullOrEmpty(path))
        {
            return null;
        }
        JsonNode? current = node;
        foreach (var seg in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            if (current is not JsonObject obj || !obj.TryGetPropertyValue(seg, out current))
            {
                return null;
            }
        }
        return current switch
        {
            JsonValue value when value.TryGetValue<string>(out var s) => s,
            // 数字/布尔等原语（gitee/github 的 id 等）：取 JSON 文本
            JsonValue value => value.ToJsonString(),
            _ => null
        };
    }

    private static string? GetValue(IReadOnlyDictionary<string, string> kv, string key) =>
        kv.TryGetValue(key, out var value) ? value : null;

    private static string RequireValue(IReadOnlyDictionary<string, string> kv, string key, string stage) =>
        GetValue(kv, key) ?? throw new ServiceException($"第三方登录{stage}失败：响应缺少 {key}");

    private static int? ParseNullableInt(string? value) =>
        int.TryParse(value, out var result) ? result : null;
}