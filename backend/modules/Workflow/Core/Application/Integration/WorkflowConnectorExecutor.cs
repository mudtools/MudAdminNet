using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Security;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.Workflow.Application.Integration;

/// <summary>
/// 连接器执行器：受控出站 HTTP 调用。
/// 仅 https、域名白名单、固定已验证 IP、禁重定向与 Cookie；Header 在保存期和变量替换后均校验。
/// 仅网络错误、408、429、5xx 且请求幂等时重试；响应超过 64KB 直接失败，不静默截断。
/// </summary>
public sealed partial class WorkflowConnectorExecutor(
    IHttpClientFactory httpClientFactory,
    IOptions<WorkflowIntegrationOptions> options,
    ILogger<WorkflowConnectorExecutor> logger)
{
    /// <summary>连接器使用的命名 HttpClient（禁用自动重定向与 Cookie）。</summary>
    public const string HttpClientName = "workflow-connector";

    /// <summary>Header 名称最大长度。</summary>
    public const int MaxHeaderNameLength = WorkflowOutboundHttpPolicy.MaxHeaderNameLength;

    /// <summary>响应体最大读取字节数。</summary>
    public const int MaxResponseBytes = 64 * 1024;

    private static readonly string[] AllowedMethods = ["GET", "POST", "PUT", "PATCH"];
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;
    private readonly WorkflowIntegrationOptions _options = options.Value;

    /// <summary>连接器调用结果。</summary>
    public sealed record ConnectorCallResult(int StatusCode, string Body);

    private sealed record HeaderSpec(string Name, string Value);
    private sealed record SignatureSpec(string Algorithm, string Header, string TimestampHeader, string NonceHeader);

    private sealed class TransientCallException(string message, Exception? innerException = null)
        : Exception(message, innerException);

    /// <summary>校验连接器配置（保存与执行前共用），返回错误列表。</summary>
    public IReadOnlyList<string> Validate(FlowConnector connector)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(connector.Code))
        {
            errors.Add("连接器编码不能为空");
        }
        else if (connector.Code.Trim().Length > 64)
        {
            errors.Add("连接器编码长度不能超过 64");
        }
        if (string.IsNullOrWhiteSpace(connector.Name))
        {
            errors.Add("连接器名称不能为空");
        }

        ValidateUrl(connector, errors);
        var method = (connector.Method ?? string.Empty).Trim().ToUpperInvariant();
        if (!AllowedMethods.Contains(method))
        {
            errors.Add($"HTTP 方法[{connector.Method}]不支持，仅允许 {string.Join('/', AllowedMethods)}");
        }
        if (connector.TimeoutMs is < 1000 or > 60_000)
        {
            errors.Add("超时必须在 1000~60000 毫秒之间");
        }
        if (connector.RetryCount is < 0 or > 5)
        {
            errors.Add("重试次数必须在 0~5 之间");
        }

        if (!WorkflowConnectorCredentialType.All.Contains(connector.CredentialType))
        {
            errors.Add($"凭据类型[{connector.CredentialType}]不支持");
        }
        else if (connector.CredentialType == WorkflowConnectorCredentialType.OAuth2Client)
        {
            errors.Add("OAuth2 客户端凭据暂未开放（计划 V3）");
        }
        else if (connector.CredentialType != WorkflowConnectorCredentialType.None
                 && string.IsNullOrWhiteSpace(connector.CredentialSecret))
        {
            errors.Add($"凭据类型[{connector.CredentialType}]必须配置密钥");
        }

        var headerErrors = ParseHeaders(connector.Headers, out var headers).ToList();
        var signatureErrors = ParseSignature(connector, out var signature).ToList();
        errors.AddRange(headerErrors);
        errors.AddRange(signatureErrors);
        if (headerErrors.Count == 0 && signatureErrors.Count == 0)
        {
            var credentialHeaders = CredentialHeaderNames(connector, signature).ToArray();
            foreach (var header in headers)
            {
                if (credentialHeaders.Contains(header.Name, StringComparer.OrdinalIgnoreCase))
                {
                    errors.Add($"Header[{header.Name}]与内置凭据头重复");
                }
            }
        }
        return errors;
    }

    private void ValidateUrl(FlowConnector connector, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(connector.BaseUrl))
        {
            errors.Add("基础地址不能为空");
            return;
        }
        if (!Uri.TryCreate(connector.BaseUrl.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps)
        {
            errors.Add("基础地址必须是合法的 https 地址");
            return;
        }
        if (uri.IsLoopback || !string.IsNullOrEmpty(uri.UserInfo))
        {
            errors.Add("基础地址不允许回环地址或携带用户信息");
            return;
        }
        if (!string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
            && IPAddress.TryParse(uri.Host, out var literal) && PublicAddressGuard.IsPrivate(literal))
        {
            errors.Add("基础地址不允许指向内网或保留地址");
            return;
        }
        EnsureWhitelisted(uri.Host, errors);
    }

    /// <summary>执行连接器调用；仅对可重试的瞬时错误按退避重试。</summary>
    public async Task<ConnectorCallResult> CallAsync(FlowConnector connector, string? path, string? body,
        IReadOnlyDictionary<string, object?> variables, IReadOnlyDictionary<string, string>? extraHeaders,
        CancellationToken ct)
    {
        var errors = Validate(connector);
        if (errors.Count > 0)
        {
            throw new DomainException($"连接器【{connector.Name}】配置不合法：{string.Join("；", errors)}");
        }

        var uri = ComposeUri(connector, path, variables);
        WorkflowOutboundHttpPolicy.EnsureNoUserInfo(uri);
        await PublicAddressGuard.EnsurePublicAsync(uri, "自动化 HTTP ", ct);

        var method = new HttpMethod((connector.Method ?? "POST").Trim().ToUpperInvariant());
        var attempts = Math.Max(0, connector.RetryCount) + 1;
        // GET/PUT 才默认视为幂等；POST/PATCH 必须显式提供非空 Idempotency-Key 才允许重试。
        var retryAllowed = string.Equals(method.Method, "GET", StringComparison.OrdinalIgnoreCase)
                           || string.Equals(method.Method, "PUT", StringComparison.OrdinalIgnoreCase)
                           || HasIdempotencyKey(connector, variables, extraHeaders);
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return await SendOnceAsync(connector, uri, method, body, variables, extraHeaders, ct);
                }
                catch (TransientCallException) when (retryAllowed && attempt < attempts)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(200 * Math.Pow(2, attempt - 1)), ct);
                }
            }
        }
        catch (TransientCallException ex)
        {
            throw new DomainException(ex.Message);
        }
    }

    private async Task<ConnectorCallResult> SendOnceAsync(FlowConnector connector, Uri uri, HttpMethod method,
        string? body, IReadOnlyDictionary<string, object?> variables,
        IReadOnlyDictionary<string, string>? extraHeaders, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(connector.TimeoutMs));

        using var request = new HttpRequestMessage(method, uri);
        if (!string.Equals(method.Method, "GET", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(body))
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        ParseHeaders(connector.Headers, out var headers);
        var usedHeaderNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in headers)
        {
            var value = ReplaceVariables(header.Value, variables);
            WorkflowOutboundHttpPolicy.EnsureHeader(header.Name, value);
            if (!usedHeaderNames.Add(header.Name)
                || !WorkflowOutboundHttpPolicy.TryAddHeader(request, header.Name, value))
            {
                throw new DomainException($"连接器【{connector.Name}】请求头[{header.Name}]重复或不合法");
            }
        }
        if (extraHeaders is not null)
        {
            foreach (var (name, template) in extraHeaders)
            {
                var normalizedName = name.Trim();
                var value = ReplaceVariables(template, variables);
                WorkflowOutboundHttpPolicy.EnsureHeader(normalizedName, value);
                if (!usedHeaderNames.Add(normalizedName)
                    || !WorkflowOutboundHttpPolicy.TryAddHeader(request, normalizedName, value))
                {
                    throw new DomainException($"连接器【{connector.Name}】请求头[{normalizedName}]重复或不合法");
                }
            }
        }
        ParseSignature(connector, out var signature);
        foreach (var credentialHeader in CredentialHeaderNames(connector, signature))
        {
            if (!usedHeaderNames.Add(credentialHeader))
            {
                throw new DomainException($"连接器【{connector.Name}】请求头[{credentialHeader}]与内置凭据头重复");
            }
        }
        ApplyCredential(connector, request, body, variables);

        var client = httpClientFactory.CreateClient(HttpClientName);
        HttpResponseMessage response;
        try
        {
            response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TransientCallException($"连接器【{connector.Name}】调用超时（{connector.TimeoutMs}ms）");
        }
        catch (HttpRequestException ex)
        {
            throw new TransientCallException($"连接器【{connector.Name}】网络错误：{ex.Message}", ex);
        }

        using (response)
        {
            try
            {
                var status = (int)response.StatusCode;
                if (status is 408 or 429 or >= 500)
                {
                    throw new TransientCallException($"连接器【{connector.Name}】调用失败：HTTP {status}");
                }

                var text = await ReadLimitedAsync(response, timeout.Token);
                if (!response.IsSuccessStatusCode)
                {
                    Log.LogWarning1(logger, connector.Code, status);
                    throw new DomainException($"连接器【{connector.Name}】调用失败：HTTP {status}");
                }
                return new ConnectorCallResult(status, text);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TransientCallException($"连接器【{connector.Name}】调用超时（{connector.TimeoutMs}ms）");
            }
            catch (HttpRequestException ex)
            {
                throw new TransientCallException($"连接器【{connector.Name}】网络错误：{ex.Message}", ex);
            }
            catch (IOException ex)
            {
                throw new TransientCallException($"连接器【{connector.Name}】网络错误：{ex.Message}", ex);
            }
        }
    }

    private static async Task<string> ReadLimitedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[8192];
        using var memory = new MemoryStream();
        while (memory.Length < MaxResponseBytes)
        {
            var read = await stream.ReadAsync(buffer, ct);
            if (read <= 0)
            {
                return Encoding.UTF8.GetString(memory.ToArray());
            }
            var take = (int)Math.Min(read, MaxResponseBytes - memory.Length);
            memory.Write(buffer, 0, take);
            if (take < read)
            {
                throw new DomainException($"连接器响应体超过 {MaxResponseBytes} 字节上限");
            }
        }

        if (await stream.ReadAsync(buffer, ct) > 0)
        {
            throw new DomainException($"连接器响应体超过 {MaxResponseBytes} 字节上限");
        }
        return Encoding.UTF8.GetString(memory.ToArray());
    }

    private static IEnumerable<string> CredentialHeaderNames(FlowConnector connector, SignatureSpec signature)
        => connector.CredentialType switch
        {
            WorkflowConnectorCredentialType.ApiKey => ["X-Api-Key"],
            WorkflowConnectorCredentialType.Bearer or WorkflowConnectorCredentialType.Basic => ["Authorization"],
            WorkflowConnectorCredentialType.Hmac => [signature.Header, signature.TimestampHeader, signature.NonceHeader],
            _ => []
        };

    private static void ApplyCredential(FlowConnector connector, HttpRequestMessage request, string? body,
        IReadOnlyDictionary<string, object?> variables)
    {
        var secret = connector.CredentialSecret ?? string.Empty;
        switch (connector.CredentialType)
        {
            case WorkflowConnectorCredentialType.None:
                break;
            case WorkflowConnectorCredentialType.ApiKey:
                AddCredentialHeader(request, "X-Api-Key", secret);
                break;
            case WorkflowConnectorCredentialType.Bearer:
                AddCredentialHeader(request, "Authorization", $"Bearer {secret}");
                break;
            case WorkflowConnectorCredentialType.Basic:
                AddCredentialHeader(request, "Authorization",
                    $"Basic {Convert.ToBase64String(Encoding.UTF8.GetBytes(secret))}");
                break;
            case WorkflowConnectorCredentialType.Hmac:
                ParseSignature(connector, out var signature);
                var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
                var nonce = Guid.NewGuid().ToString("N");
                var message = $"{timestamp}\n{nonce}\n{ReplaceVariables(body ?? string.Empty, variables)}";
                using (var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret)))
                {
                    AddCredentialHeader(request, signature.Header,
                        Convert.ToHexStringLower(hmac.ComputeHash(Encoding.UTF8.GetBytes(message))));
                }
                AddCredentialHeader(request, signature.TimestampHeader, timestamp);
                AddCredentialHeader(request, signature.NonceHeader, nonce);
                break;
            default:
                throw new DomainException($"连接器【{connector.Name}】凭据类型[{connector.CredentialType}]不支持");
        }
    }

    private static void AddCredentialHeader(HttpRequestMessage request, string name, string value)
    {
        WorkflowOutboundHttpPolicy.EnsureHeaderValue(name, value);
        if (!request.Headers.TryAddWithoutValidation(name, value))
        {
            throw new DomainException($"请求头[{name}]不合法");
        }
    }

    private Uri ComposeUri(FlowConnector connector, string? path, IReadOnlyDictionary<string, object?> variables)
    {
        var baseUri = new Uri(connector.BaseUrl.Trim());
        if (string.IsNullOrWhiteSpace(path))
        {
            return baseUri;
        }

        var rendered = ReplaceVariables(path.Trim(), variables);
        if (Uri.TryCreate(rendered, UriKind.Absolute, out var absolute))
        {
            if (absolute.Scheme != Uri.UriSchemeHttps)
            {
                throw new DomainException($"连接器【{connector.Name}】不允许调用非 https 地址");
            }
            WorkflowOutboundHttpPolicy.EnsureNoUserInfo(absolute);
            EnsureWhitelisted(absolute.Host);
            return absolute;
        }

        return new Uri(baseUri.ToString().TrimEnd('/') + "/" + rendered.TrimStart('/'));
    }

    private void EnsureWhitelisted(string host, List<string>? errors = null)
    {
        var allowed = _options.AllowedHosts;
        if (allowed is not { Length: > 0 } || allowed.Any(pattern => HostMatches(host, pattern)))
        {
            return;
        }
        var message = $"域名[{host}]不在白名单内";
        if (errors is null)
        {
            throw new DomainException(message);
        }
        errors.Add(message);
    }

    private static bool HostMatches(string host, string pattern)
    {
        var rule = pattern.Trim();
        return rule.StartsWith("*.", StringComparison.Ordinal)
            ? host.EndsWith(rule[1..], StringComparison.OrdinalIgnoreCase)
            : string.Equals(host, rule, StringComparison.OrdinalIgnoreCase);
    }

    private static List<string> ParseHeaders(string? headers, out List<HeaderSpec> parsed)
    {
        parsed = [];
        if (string.IsNullOrWhiteSpace(headers))
        {
            return [];
        }

        List<HeaderSpec>? items;
        try
        {
            items = JsonSerializer.Deserialize<List<HeaderSpec>>(headers, JsonOptions);
        }
        catch (JsonException)
        {
            return ["自定义 Header 必须是 JSON 数组：[{\"name\":\"X-A\",\"value\":\"v\"}]"];
        }

        var errors = new List<string>();
        foreach (var item in items ?? [])
        {
            var name = item.Name?.Trim() ?? string.Empty;
            var value = item.Value ?? string.Empty;
            var error = WorkflowOutboundHttpPolicy.ValidateHeader(name, value);
            if (error is not null)
            {
                errors.Add(error);
                continue;
            }
            if (parsed.Any(existing => string.Equals(existing.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add($"Header[{name}]重复");
                continue;
            }
            parsed.Add(new HeaderSpec(name, value));
        }
        return errors;
    }

    private static List<string> ParseSignature(FlowConnector connector, out SignatureSpec signature)
    {
        signature = new SignatureSpec("HMAC-SHA256", "X-Signature", "X-Timestamp", "X-Nonce");
        if (string.IsNullOrWhiteSpace(connector.Signature))
        {
            return [];
        }

        SignatureSpec? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<SignatureSpec>(connector.Signature, JsonOptions);
        }
        catch (JsonException)
        {
            return ["签名参数必须是 JSON 对象"];
        }
        if (parsed is null)
        {
            return [];
        }

        var errors = new List<string>();
        if (!string.Equals(parsed.Algorithm, "HMAC-SHA256", StringComparison.OrdinalIgnoreCase))
        {
            errors.Add($"签名算法[{parsed.Algorithm}]不支持，仅允许 HMAC-SHA256");
        }
        foreach (var name in new[] { parsed.Header, parsed.TimestampHeader, parsed.NonceHeader })
        {
            var error = WorkflowOutboundHttpPolicy.ValidateHeader(name, string.Empty);
            if (error is not null)
            {
                errors.Add(error);
            }
        }
        var names = new[] { parsed.Header, parsed.TimestampHeader, parsed.NonceHeader };
        if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length)
        {
            errors.Add("签名 Header 名称不能重复");
        }
        foreach (var name in names)
        {
            if (string.Equals(name?.Trim(), "Idempotency-Key", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name?.Trim(), "Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                errors.Add("签名 Header 不能占用幂等键或 Content-Type");
            }
        }
        if (errors.Count == 0)
        {
            signature = new SignatureSpec("HMAC-SHA256", parsed.Header.Trim(), parsed.TimestampHeader.Trim(),
                parsed.NonceHeader.Trim());
        }
        return errors;
    }

    private static bool HasIdempotencyKey(FlowConnector connector,
        IReadOnlyDictionary<string, object?> variables, IReadOnlyDictionary<string, string>? extraHeaders)
    {
        ParseHeaders(connector.Headers, out var headers);
        return headers.Any(header => string.Equals(header.Name, "Idempotency-Key", StringComparison.OrdinalIgnoreCase)
                                     && !string.IsNullOrWhiteSpace(ReplaceVariables(header.Value, variables)))
               || extraHeaders is not null && extraHeaders.Any(header =>
                   string.Equals(header.Key, "Idempotency-Key", StringComparison.OrdinalIgnoreCase)
                   && !string.IsNullOrWhiteSpace(ReplaceVariables(header.Value, variables)));
    }

    private static string ReplaceVariables(string text, IReadOnlyDictionary<string, object?> variables)
    {
        var result = text;
        foreach (var (key, value) in variables)
        {
            result = result.Replace($"${{{key}}}", value?.ToString() ?? string.Empty,
                StringComparison.OrdinalIgnoreCase);
        }
        return result;
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "连接器 {Code} 调用失败：HTTP {Status}")]
        public static partial void LogWarning1(ILogger logger, string code, int status);
    }
}
