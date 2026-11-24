using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Integration;

/// <summary>
/// 连接器执行器：受控出站 HTTP 调用（ADR-08）。
/// 约束：仅 https、域名白名单（配置 <c>Workflow:Integration:AllowedHosts</c>，为空表示仅做公网校验）、
/// 禁回环/私网/重定向、Header 白名单 + 禁 CRLF、内置凭据枚举、超时与有限重试、响应大小上限；密钥不出现在日志与错误文案中。
/// </summary>
public sealed partial class WorkflowConnectorExecutor(
    IHttpClientFactory httpClientFactory,
    IConfiguration configuration,
    ILogger<WorkflowConnectorExecutor> logger)
{
    /// <summary>连接器使用的命名 HttpClient（禁用自动重定向与 Cookie）</summary>
    public const string HttpClientName = "workflow-connector";

    /// <summary>Header 名单一长度上限</summary>
    public const int MaxHeaderNameLength = 64;

    /// <summary>响应体最大读取字节数</summary>
    public const int MaxResponseBytes = 64 * 1024;

    /// <summary>禁止设置的请求头（由 HttpClient 管理，或可被用于请求走私/凭据泄露）</summary>
    public static readonly string[] ForbiddenHeaders =
    [
        "Host", "Content-Length", "Transfer-Encoding", "Connection", "Cookie", "Authorization",
        "Proxy-Authorization", "Upgrade", "TE", "Trailer"
    ];

    private static readonly string[] AllowedMethods = ["GET", "POST", "PUT", "PATCH"];

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>连接器调用结果</summary>
    public sealed record ConnectorCallResult(int StatusCode, string Body);

    /// <summary>连接器 Header 配置项</summary>
    private sealed record HeaderSpec(string Name, string Value);

    /// <summary>HMAC 签名参数（内置实现，不接受脚本）</summary>
    private sealed record SignatureSpec(string Algorithm, string Header, string TimestampHeader, string NonceHeader);

    /// <summary>校验连接器配置（保存与执行前共用），返回错误列表</summary>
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

        errors.AddRange(ParseHeaders(connector.Headers, out _));
        errors.AddRange(ParseSignature(connector, out _));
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
            && IPAddress.TryParse(uri.Host, out var literal) && IsPrivate(literal))
        {
            errors.Add("基础地址不允许指向内网地址");
            return;
        }

        var allowed = configuration.GetSection("Workflow:Integration:AllowedHosts").Get<string[]>();
        if (allowed is { Length: > 0 } && !allowed.Any(pattern => HostMatches(uri.Host, pattern)))
        {
            errors.Add($"基础地址域名[{uri.Host}]不在白名单内");
        }
    }

    /// <summary>执行一次连接器调用；失败按重试次数退避重试，最终失败抛业务异常</summary>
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
        await WorkflowAutomationExecutor.EnsurePublicAddressAsync(uri);

        var method = new HttpMethod((connector.Method ?? "POST").Trim().ToUpperInvariant());
        var attempts = Math.Max(0, connector.RetryCount) + 1;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await SendOnceAsync(connector, uri, method, body, variables, extraHeaders, ct);
            }
            catch (DomainException) when (attempt < attempts)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(200 * Math.Pow(2, attempt - 1)), ct);
            }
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
        foreach (var header in headers)
        {
            request.Headers.TryAddWithoutValidation(header.Name, ReplaceVariables(header.Value, variables));
        }
        if (extraHeaders is not null)
        {
            foreach (var (name, value) in extraHeaders)
            {
                if (ForbiddenHeaders.Any(forbidden => string.Equals(forbidden, name, StringComparison.OrdinalIgnoreCase)))
                {
                    throw new DomainException($"连接器【{connector.Name}】不允许设置请求头[{name}]");
                }
                if (value.Contains('\r') || value.Contains('\n'))
                {
                    throw new DomainException($"连接器【{connector.Name}】请求头[{name}]的值不允许包含换行");
                }
                if (!request.Headers.TryAddWithoutValidation(name, ReplaceVariables(value, variables)))
                {
                    throw new DomainException($"连接器【{connector.Name}】请求头[{name}]不合法");
                }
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
            throw new DomainException($"连接器【{connector.Name}】调用超时（{connector.TimeoutMs}ms）");
        }
        catch (HttpRequestException ex)
        {
            throw new DomainException($"连接器【{connector.Name}】网络错误：{ex.Message}");
        }

        using (response)
        {
            var status = (int)response.StatusCode;
            var text = await ReadLimitedAsync(response, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                Log.LogWarning1(logger, connector.Code, status);
                throw new DomainException($"连接器【{connector.Name}】调用失败：HTTP {status}");
            }
            return new ConnectorCallResult(status, text);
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
                break;
            }
            var take = (int)Math.Min(read, MaxResponseBytes - memory.Length);
            memory.Write(buffer, 0, take);
            if (take < read)
            {
                break;
            }
        }
        return Encoding.UTF8.GetString(memory.ToArray());
    }

    private void ApplyCredential(FlowConnector connector, HttpRequestMessage request, string? body,
        IReadOnlyDictionary<string, object?> variables)
    {
        var secret = connector.CredentialSecret ?? string.Empty;
        switch (connector.CredentialType)
        {
            case WorkflowConnectorCredentialType.None:
                break;
            case WorkflowConnectorCredentialType.ApiKey:
                request.Headers.TryAddWithoutValidation("X-Api-Key", secret);
                break;
            case WorkflowConnectorCredentialType.Bearer:
                request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {secret}");
                break;
            case WorkflowConnectorCredentialType.Basic:
                var token = Convert.ToBase64String(Encoding.UTF8.GetBytes(secret));
                request.Headers.TryAddWithoutValidation("Authorization", $"Basic {token}");
                break;
            case WorkflowConnectorCredentialType.Hmac:
                ParseSignature(connector, out var signature);
                var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
                var nonce = Guid.NewGuid().ToString("N");
                var message = $"{timestamp}\n{nonce}\n{ReplaceVariables(body ?? string.Empty, variables)}";
                using (var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret)))
                {
                    request.Headers.TryAddWithoutValidation(signature.Header,
                        Convert.ToHexStringLower(hmac.ComputeHash(Encoding.UTF8.GetBytes(message))));
                }
                request.Headers.TryAddWithoutValidation(signature.TimestampHeader, timestamp);
                request.Headers.TryAddWithoutValidation(signature.NonceHeader, nonce);
                break;
            default:
                throw new DomainException($"连接器【{connector.Name}】凭据类型[{connector.CredentialType}]不支持");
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
            EnsureWhitelisted(connector, absolute.Host);
            return absolute;
        }

        var baseText = baseUri.ToString();
        return new Uri(baseText.TrimEnd('/') + "/" + rendered.TrimStart('/'));
    }

    private void EnsureWhitelisted(FlowConnector connector, string host)
    {
        var allowed = configuration.GetSection("Workflow:Integration:AllowedHosts").Get<string[]>();
        if (allowed is { Length: > 0 } && !allowed.Any(pattern => HostMatches(host, pattern)))
        {
            throw new DomainException($"连接器【{connector.Name}】域名[{host}]不在白名单内");
        }
    }

    private static bool HostMatches(string host, string pattern)
    {
        var rule = pattern.Trim();
        if (rule.StartsWith("*.", StringComparison.Ordinal))
        {
            return host.EndsWith(rule[1..], StringComparison.OrdinalIgnoreCase);
        }
        return string.Equals(host, rule, StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> ParseHeaders(string? headers, out List<HeaderSpec> parsed)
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
            if (name.Length == 0 || name.Length > MaxHeaderNameLength
                || !name.All(ch => char.IsLetterOrDigit(ch) || ch == '-'))
            {
                errors.Add($"Header 名称[{name}]不合法");
                continue;
            }
            if (ForbiddenHeaders.Any(forbidden => string.Equals(forbidden, name, StringComparison.OrdinalIgnoreCase)))
            {
                errors.Add($"Header[{name}]不允许自定义");
                continue;
            }
            if (value.Contains('\r') || value.Contains('\n'))
            {
                errors.Add($"Header[{name}]的值不允许包含换行");
                continue;
            }
            parsed.Add(new HeaderSpec(name, value));
        }
        return errors;
    }

    private IEnumerable<string> ParseSignature(FlowConnector connector, out SignatureSpec signature)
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
        if (string.IsNullOrWhiteSpace(parsed.Header) || string.IsNullOrWhiteSpace(parsed.TimestampHeader)
            || string.IsNullOrWhiteSpace(parsed.NonceHeader))
        {
            errors.Add("签名 Header 名称不能为空");
        }
        if (errors.Count == 0)
        {
            signature = new SignatureSpec("HMAC-SHA256", parsed.Header.Trim(), parsed.TimestampHeader.Trim(),
                parsed.NonceHeader.Trim());
        }
        return errors;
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

    private static bool IsPrivate(IPAddress address)
    {
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv6LinkLocal || address.IsIPv6SiteLocal)
            {
                return true;
            }
            var bytes = address.GetAddressBytes();
            return (bytes[0] & 0xFE) == 0xFC;
        }

        var parts = address.GetAddressBytes();
        return parts[0] switch
        {
            10 => true,
            127 => true,
            169 when parts[1] == 254 => true,
            172 when parts[1] is >= 16 and <= 31 => true,
            192 when parts[1] == 168 => true,
            _ => false
        };
    }

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "连接器 {Code} 调用失败：HTTP {Status}")]
        public static partial void LogWarning1(ILogger logger, string code, int status);
    }
}
