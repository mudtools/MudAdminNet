using System.Globalization;
using System.Security.Cryptography;
using System.Text;

using MudAdmin.Modules.Workflow.Domain;

namespace MudAdmin.Modules.Workflow.Application.Integration;

/// <summary>
/// 连接器请求构造：URI 拼装、变量替换、自定义/额外 Header 的二次校验与去重、凭据与签名头生成。
/// 不发送请求；Header/签名的 JSON 解析复用 <see cref="WorkflowConnectorConfigValidator"/> 的唯一实现。
/// </summary>
public sealed class WorkflowConnectorRequestFactory
{
    /// <summary>拼装目标 URI：空路径用基础地址；绝对路径必须是 https 且不得携带用户信息。</summary>
    internal static Uri ComposeUri(FlowConnector connector, string? path, IReadOnlyDictionary<string, object?> variables)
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
            return absolute;
        }

        return new Uri(baseUri.ToString().TrimEnd('/') + "/" + rendered.TrimStart('/'));
    }

    /// <summary>GET/PUT 天然幂等；POST/PATCH 需显式非空 Idempotency-Key（含额外头）。</summary>
    internal static bool HasIdempotencyKey(FlowConnector connector,
        IReadOnlyDictionary<string, object?> variables, IReadOnlyDictionary<string, string>? extraHeaders)
    {
        WorkflowConnectorConfigValidator.ParseHeaders(connector.Headers, out var headers);
        return headers.Any(header => string.Equals(header.Name, "Idempotency-Key", StringComparison.OrdinalIgnoreCase)
                                     && !string.IsNullOrWhiteSpace(ReplaceVariables(header.Value, variables)))
               || extraHeaders is not null && extraHeaders.Any(header =>
                   string.Equals(header.Key, "Idempotency-Key", StringComparison.OrdinalIgnoreCase)
                   && !string.IsNullOrWhiteSpace(ReplaceVariables(header.Value, variables)));
    }

    /// <summary>构造请求：方法/体、自定义与额外 Header、内置凭据与 HMAC 签名头。</summary>
    internal static HttpRequestMessage CreateRequest(FlowConnector connector, Uri uri, HttpMethod method, string? body,
        IReadOnlyDictionary<string, object?> variables, IReadOnlyDictionary<string, string>? extraHeaders)
    {
        var request = new HttpRequestMessage(method, uri);
        if (!string.Equals(method.Method, "GET", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(body))
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        WorkflowConnectorConfigValidator.ParseHeaders(connector.Headers, out var headers);
        var usedHeaderNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var header in headers)
        {
            AddValidatedHeader(request, usedHeaderNames, connector.Name, header.Name, header.Value, variables);
        }
        if (extraHeaders is not null)
        {
            foreach (var (name, template) in extraHeaders)
            {
                AddValidatedHeader(request, usedHeaderNames, connector.Name, name.Trim(), template, variables);
            }
        }
        WorkflowConnectorConfigValidator.ParseSignature(connector, out var signature);
        foreach (var credentialHeader in WorkflowConnectorConfigValidator.CredentialHeaderNames(connector, signature))
        {
            if (!usedHeaderNames.Add(credentialHeader))
            {
                throw new DomainException($"连接器【{connector.Name}】请求头[{credentialHeader}]与内置凭据头重复");
            }
        }
        ApplyCredential(connector, request, body, variables, signature);
        return request;
    }

    /// <summary>变量占位符替换（${key}，忽略大小写）。</summary>
    internal static string ReplaceVariables(string text, IReadOnlyDictionary<string, object?> variables)
    {
        var result = text;
        foreach (var (key, value) in variables)
        {
            result = result.Replace($"${{{key}}}", value?.ToString() ?? string.Empty,
                StringComparison.OrdinalIgnoreCase);
        }
        return result;
    }

    private static void AddValidatedHeader(HttpRequestMessage request, HashSet<string> usedHeaderNames,
        string connectorName, string name, string template, IReadOnlyDictionary<string, object?> variables)
    {
        var value = ReplaceVariables(template, variables);
        WorkflowOutboundHttpPolicy.EnsureHeader(name, value);
        if (!usedHeaderNames.Add(name)
            || !WorkflowOutboundHttpPolicy.TryAddHeader(request, name, value))
        {
            throw new DomainException($"连接器【{connectorName}】请求头[{name}]重复或不合法");
        }
    }

    private static void ApplyCredential(FlowConnector connector, HttpRequestMessage request, string? body,
        IReadOnlyDictionary<string, object?> variables, WorkflowConnectorSignature signature)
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
}
