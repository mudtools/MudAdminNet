using System.Net;
using System.Text.Json;

using MudAdmin.Modules.Workflow.Domain;
using MudAdmin.SharedKernel.Security;
using MudAdmin.SharedKernel.Serialization;

namespace MudAdmin.Modules.Workflow.Application.Integration;

/// <summary>
/// 连接器保存期配置校验：编码/名称、URL（https + 禁回环/私网/用户信息 + 主机白名单）、方法/超时/重试边界、
/// 凭据类型与密钥、Header 与签名解析、凭据头重复检查。文案与顺序与源实现一致。
/// </summary>
public sealed class WorkflowConnectorConfigValidator(WorkflowConnectorOutboundPolicy outboundPolicy)
{
    private static readonly string[] AllowedMethods = ["GET", "POST", "PUT", "PATCH"];
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Web;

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

    /// <summary>解析自定义 Header（唯一实现，运行期构造复用）；非法项不进结果。</summary>
    internal static List<string> ParseHeaders(string? headers, out List<WorkflowConnectorHeader> parsed)
    {
        parsed = [];
        if (string.IsNullOrWhiteSpace(headers))
        {
            return [];
        }

        List<WorkflowConnectorHeader>? items;
        try
        {
            items = JsonSerializer.Deserialize<List<WorkflowConnectorHeader>>(headers, JsonOptions);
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
            parsed.Add(new WorkflowConnectorHeader(name, value));
        }
        return errors;
    }

    /// <summary>解析签名参数（唯一实现，运行期构造复用）；失败时保留内置缺省签名。</summary>
    internal static List<string> ParseSignature(FlowConnector connector, out WorkflowConnectorSignature signature)
    {
        signature = new WorkflowConnectorSignature("HMAC-SHA256", "X-Signature", "X-Timestamp", "X-Nonce");
        if (string.IsNullOrWhiteSpace(connector.Signature))
        {
            return [];
        }

        WorkflowConnectorSignature? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<WorkflowConnectorSignature>(connector.Signature, JsonOptions);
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
        var names = new[] { parsed.Header, parsed.TimestampHeader, parsed.NonceHeader };
        foreach (var name in names)
        {
            var error = WorkflowOutboundHttpPolicy.ValidateHeader(name, string.Empty);
            if (error is not null)
            {
                errors.Add(error);
            }
        }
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
            signature = new WorkflowConnectorSignature("HMAC-SHA256", parsed.Header.Trim(), parsed.TimestampHeader.Trim(),
                parsed.NonceHeader.Trim());
        }
        return errors;
    }

    /// <summary>内置凭据占用的 Header 名（用于重复检查与运行期去重）。</summary>
    internal static IEnumerable<string> CredentialHeaderNames(FlowConnector connector,
        WorkflowConnectorSignature signature)
        => connector.CredentialType switch
        {
            WorkflowConnectorCredentialType.ApiKey => ["X-Api-Key"],
            WorkflowConnectorCredentialType.Bearer or WorkflowConnectorCredentialType.Basic => ["Authorization"],
            WorkflowConnectorCredentialType.Hmac => [signature.Header, signature.TimestampHeader, signature.NonceHeader],
            _ => []
        };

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
        try
        {
            outboundPolicy.EnsureHostAllowed(uri, "连接器 ");
        }
        catch (DomainException ex)
        {
            errors.Add(ex.Message);
        }
    }
}
