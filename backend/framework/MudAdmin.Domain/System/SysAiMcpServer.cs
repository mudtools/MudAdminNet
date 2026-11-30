using System.Text.Json;
using System.Text.RegularExpressions;

using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Utils;

namespace MudAdmin.Domain.System;

/// <summary>MCP 服务聚合；端点与加密请求头可热更新，名称唯一且状态仅支持启用/停用。</summary>
public sealed class SysAiMcpServer : ConcurrencyEntity, IAggregateRoot
{
    public const int MaxNameLength = 50;
    public const int MaxEndpointLength = 500;
    public const int MaxHeaderCount = 30;
    public const int MaxHeaderNameLength = 1000;
    public const int MaxHeaderValueLength = 1000;
    public const int MaxHeadersJsonLength = 8000;
    public const int MaxEncryptedHeadersJsonLength = 16_000;

    private static readonly Regex HeaderNamePattern = new(
        "^[!#$%&'*+\\-.^_`|~0-9A-Za-z]+$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public long Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Endpoint { get; set; } = string.Empty;

    /// <summary>字符串值对象 JSON；列加密后持久化，任何响应都不回正文。</summary>
    [EncryptField(Algorithm = EncryptAlgorithm.Aes)]
    public string? HeadersJson { get; set; }

    public string? Description { get; set; }

    public string Status { get; set; } = SystemConstants.Normal;

    public static SysAiMcpServer Create(string? name, string? endpoint,
        IReadOnlyDictionary<string, string>? headers, string? description, string? status)
        => new()
        {
            Name = NormalizeName(name),
            Endpoint = NormalizeEndpoint(endpoint),
            HeadersJson = NormalizeHeaders(headers),
            Description = NormalizeDescription(description),
            Status = NormalizeStatus(status)
        };

    /// <summary>修改详情；名称为空串会触发校验，null 表示保持。Headers 的 null/清空语义由 clearHeaders 明确区分。</summary>
    public void UpdateDetails(string? name, string? endpoint, IReadOnlyDictionary<string, string>? headers,
        bool clearHeaders, string? description, string? status)
    {
        if (name is not null)
        {
            Name = NormalizeName(name);
        }
        if (endpoint is not null)
        {
            Endpoint = NormalizeEndpoint(endpoint);
        }
        if (clearHeaders)
        {
            HeadersJson = null;
        }
        else if (headers is not null)
        {
            HeadersJson = NormalizeHeaders(headers);
        }
        if (description is not null)
        {
            Description = NormalizeDescription(description);
        }
        if (status is not null)
        {
            Status = NormalizeStatus(status);
        }
    }

    public void ChangeStatus(string? status) => Status = NormalizeStatus(status);

    public static bool IsValidName(string? name)
        => !string.IsNullOrWhiteSpace(name)
           && name.Trim().Length <= MaxNameLength
           && ValidationPatterns.AiModelKey().IsMatch(name.Trim());

    public static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainException("MCP 服务名称不能为空");
        }
        var value = name.Trim();
        if (value.Length > MaxNameLength)
        {
            throw new DomainException($"MCP 服务名称不能超过 {MaxNameLength} 个字符");
        }
        if (!IsValidName(value))
        {
            throw new DomainException("MCP 服务名称只允许小写字母、数字、连字符与下划线，且不能以连字符/下划线开头");
        }
        return value;
    }

    public static void ValidateEndpoint(string? endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            throw new DomainException("MCP 服务端点不能为空");
        }
        var value = endpoint.Trim();
        if (value.Length > MaxEndpointLength)
        {
            throw new DomainException($"MCP 服务端点不能超过 {MaxEndpointLength} 个字符");
        }
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new DomainException("MCP 服务端点必须是 http/https 绝对地址");
        }
    }

    public static string NormalizeEndpoint(string? endpoint)
    {
        ValidateEndpoint(endpoint);
        return endpoint!.Trim();
    }

    /// <summary>规范化请求头；null 或空集合落为 null，非空集合输出确定性 JSON。</summary>
    public static string? NormalizeHeaders(IReadOnlyDictionary<string, string>? headers)
        => headers is null || headers.Count == 0 ? null : SerializeHeaders(headers);

    /// <summary>序列化并校验字符串值对象；异常消息不包含任何请求头值。</summary>
    public static string SerializeHeaders(IReadOnlyDictionary<string, string> headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        if (headers.Count > MaxHeaderCount)
        {
            throw new DomainException($"MCP 请求头不能超过 {MaxHeaderCount} 项");
        }

        var normalized = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in headers)
        {
            ValidateHeaderName(key);
            if (!names.Add(key))
            {
                throw new DomainException("MCP 请求头名称不能重复");
            }
            if (value is null)
            {
                throw new DomainException("MCP 请求头的值必须是字符串");
            }
            ValidateHeaderValue(value);
            if (!normalized.TryAdd(key, value))
            {
                throw new DomainException("MCP 请求头名称不能重复");
            }
        }

        var json = JsonSerializer.Serialize(normalized);
        if (json.Length > MaxHeadersJsonLength)
        {
            throw new DomainException($"MCP 请求头序列化正文不能超过 {MaxHeadersJsonLength} 个字符");
        }
        return json;
    }

    /// <summary>解析持久化请求头；仅接受字符串值对象，并再次执行保存侧全部限制。</summary>
    public static IReadOnlyDictionary<string, string> ParseHeaders(string? headersJson)
    {
        if (string.IsNullOrWhiteSpace(headersJson))
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        if (headersJson.Length > MaxHeadersJsonLength)
        {
            throw new DomainException($"MCP 请求头序列化正文不能超过 {MaxHeadersJsonLength} 个字符");
        }

        Dictionary<string, string> headers;
        try
        {
            using var document = JsonDocument.Parse(headersJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new DomainException("MCP 请求头 JSON 必须是字符串值对象");
            }
            headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (headers.Count >= MaxHeaderCount)
                {
                    throw new DomainException($"MCP 请求头不能超过 {MaxHeaderCount} 项");
                }
                if (property.Value.ValueKind != JsonValueKind.String)
                {
                    throw new DomainException("MCP 请求头的值必须是字符串");
                }
                var name = property.Name;
                var value = property.Value.GetString()!;
                if (!headers.TryAdd(name, value))
                {
                    throw new DomainException("MCP 请求头名称不能重复");
                }
            }
        }
        catch (JsonException)
        {
            throw new DomainException("MCP 请求头 JSON 格式不合法");
        }

        _ = SerializeHeaders(headers);
        return headers;
    }

    /// <summary>只返回请求头名称，按固定顺序输出，绝不暴露请求头值。</summary>
    public static IReadOnlyList<string> ParseHeaderNames(string? headersJson)
        => ParseHeaders(headersJson).Keys.OrderBy(key => key, StringComparer.Ordinal).ToArray();

    private static void ValidateHeaderName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            throw new DomainException("MCP 请求头名称不能为空");
        }
        if (name.Length > MaxHeaderNameLength)
        {
            throw new DomainException($"MCP 请求头名称不能超过 {MaxHeaderNameLength} 个字符");
        }
        if (!HeaderNamePattern.IsMatch(name))
        {
            throw new DomainException("MCP 请求头名称格式不合法");
        }
    }

    private static void ValidateHeaderValue(string value)
    {
        if (value.Length > MaxHeaderValueLength)
        {
            throw new DomainException($"MCP 请求头值不能超过 {MaxHeaderValueLength} 个字符");
        }
        foreach (var character in value)
        {
            if (character is '\r' or '\n' || (character < ' ' && character != '\t') || character == '\u007f')
            {
                throw new DomainException("MCP 请求头值包含非法控制字符");
            }
        }
    }

    private static string NormalizeStatus(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return SystemConstants.Normal;
        }
        var value = status.Trim();
        return value is SystemConstants.Normal or SystemConstants.Disable
            ? value
            : throw new DomainException("MCP 服务状态只支持 0（启用）或 1（停用）");
    }

    private static string? NormalizeDescription(string? description)
        => string.IsNullOrWhiteSpace(description) ? null : description.Trim();
}
