using System.Text.Json;
using System.Text.RegularExpressions;

using MudAdmin.SharedKernel.Attributes;
using MudAdmin.SharedKernel.Constants;
using MudAdmin.SharedKernel.Domain;
using MudAdmin.SharedKernel.Serialization;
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

    public const string TransportAuto = "auto";
    public const string TransportStreamableHttp = "streamable_http";
    public const string TransportSse = "sse";
    public const string TransportStdio = "stdio";
    public const int MaxTransportTypeLength = 20;
    public const int MaxCommandLength = 500;
    public const int MaxArgumentCount = 50;
    public const int MaxArgumentLength = 1000;
    public const int MaxArgumentsJsonLength = 8000;
    public const int MaxEnvironmentCount = 30;
    public const int MaxEnvironmentJsonLength = 8000;
    public const int MaxEncryptedEnvironmentJsonLength = 16_000;

    /// <summary>启用的工具名上限（超过说明服务端工具已严重膨胀）</summary>
    public const int MaxEnabledToolCount = 200;

    /// <summary>单个工具名长度上限</summary>
    public const int MaxEnabledToolNameLength = 200;

    /// <summary>启用工具 JSON 长度上限</summary>
    public const int MaxEnabledToolsJsonLength = 8000;

    private static readonly Regex HeaderNamePattern = new(
        "^[!#$%&'*+\\-.^_`|~0-9A-Za-z]+$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>配置 JSON 序列化选项（camelCase + 保留 null，落库往返一致）</summary>
    private static readonly JsonSerializerOptions JsonOptions = JsonDefaults.Storage;

    public long Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Endpoint { get; set; } = string.Empty;

    /// <summary>传输类型（auto/streamable_http/sse/stdio；默认 auto 由客户端探测 HTTP 传输模式）</summary>
    public string TransportType { get; set; } = TransportAuto;

    /// <summary>stdio 启动命令（仅 stdio 传输）</summary>
    public string? Command { get; set; }

    /// <summary>stdio 启动参数（JSON 字符串数组）</summary>
    public string? ArgumentsJson { get; set; }

    /// <summary>stdio 环境变量（JSON 字符串对象；列加密，响应只回名称）</summary>
    [EncryptField(Algorithm = EncryptAlgorithm.Aes)]
    public string? EnvironmentJson { get; set; }

    /// <summary>字符串值对象 JSON；列加密后持久化，任何响应都不回正文。</summary>
    [EncryptField(Algorithm = EncryptAlgorithm.Aes)]
    public string? HeadersJson { get; set; }

    /// <summary>启用的工具名清单（JSON 字符串数组；空 = 全量工具）。</summary>
    public string? EnabledToolsJson { get; set; }

    public string? Description { get; set; }

    public string Status { get; set; } = SystemConstants.Normal;

    public static SysAiMcpServer Create(string? name, string? endpoint,
        IReadOnlyDictionary<string, string>? headers, string? description, string? status,
        string? transportType = null, string? command = null, IReadOnlyList<string>? arguments = null,
        IReadOnlyDictionary<string, string>? environment = null,
        IReadOnlyList<string>? enabledTools = null)
    {
        var transport = NormalizeTransport(transportType);
        var normalizedCommand = NormalizeCommand(transport, command);
        var normalizedEndpoint = transport == TransportStdio ? string.Empty : NormalizeEndpoint(endpoint);
        return new SysAiMcpServer
        {
            Name = NormalizeName(name),
            Endpoint = normalizedEndpoint,
            TransportType = transport,
            Command = normalizedCommand,
            ArgumentsJson = SerializeArguments(arguments),
            EnvironmentJson = NormalizeEnvironment(environment),
            HeadersJson = NormalizeHeaders(headers),
            EnabledToolsJson = SerializeEnabledTools(enabledTools),
            Description = NormalizeDescription(description),
            Status = NormalizeStatus(status)
        };
    }

    /// <summary>修改详情；名称为空串会触发校验，null 表示保持。Headers 的 null/清空语义由 clearHeaders 明确区分。</summary>
    public void UpdateDetails(string? name, string? endpoint, IReadOnlyDictionary<string, string>? headers,
        bool clearHeaders, string? description, string? status, string? transportType = null,
        string? command = null, IReadOnlyList<string>? arguments = null,
        IReadOnlyDictionary<string, string>? environment = null,
        IReadOnlyList<string>? enabledTools = null)
    {
        var nextTransport = transportType is null ? TransportType : NormalizeTransport(transportType);
        // 非 stdio 传输不保留命令（切回 HTTP 时清理历史 stdio 配置）
        var nextCommand = nextTransport != TransportStdio
            ? null
            : command is null ? Command : NormalizeCommand(nextTransport, command);
        string nextEndpoint;
        if (nextTransport == TransportStdio)
        {
            nextEndpoint = string.Empty;
        }
        else if (endpoint is not null)
        {
            nextEndpoint = NormalizeEndpoint(endpoint);
        }
        else if (string.IsNullOrWhiteSpace(Endpoint))
        {
            throw new DomainException("MCP 服务端点不能为空");
        }
        else
        {
            nextEndpoint = Endpoint;
        }
        if (nextTransport == TransportStdio && string.IsNullOrWhiteSpace(nextCommand))
        {
            throw new DomainException("stdio 传输必须配置启动命令");
        }

        TransportType = nextTransport;
        Command = nextCommand;
        Endpoint = nextEndpoint;
        if (arguments is not null)
        {
            ArgumentsJson = SerializeArguments(arguments);
        }
        if (environment is not null)
        {
            EnvironmentJson = NormalizeEnvironment(environment);
        }
        if (enabledTools is not null)
        {
            EnabledToolsJson = SerializeEnabledTools(enabledTools);
        }
        if (name is not null)
        {
            Name = NormalizeName(name);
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

    /// <summary>传输类型归一（大小写不敏感）；默认 auto。</summary>
    public static string NormalizeTransport(string? transportType)
    {
        if (string.IsNullOrWhiteSpace(transportType))
        {
            return TransportAuto;
        }
        var value = transportType.Trim().ToLowerInvariant();
        return value is TransportAuto or TransportStreamableHttp or TransportSse or TransportStdio
            ? value
            : throw new DomainException("MCP 传输类型仅支持 auto、streamable_http、sse、stdio");
    }

    /// <summary>stdio 命令归一：非 stdio 忽略命令；stdio 必须提供。</summary>
    public static string? NormalizeCommand(string transport, string? command)
    {
        if (transport != TransportStdio)
        {
            return null;
        }
        if (string.IsNullOrWhiteSpace(command))
        {
            throw new DomainException("stdio 传输必须配置启动命令");
        }
        var value = command.Trim();
        if (value.Length > MaxCommandLength)
        {
            throw new DomainException($"MCP 启动命令不能超过 {MaxCommandLength} 个字符");
        }
        return value;
    }

    /// <summary>启动参数归一：null/空集合落为 null，非空按 JSON 字符串数组持久化。</summary>
    public static string? SerializeArguments(IReadOnlyList<string>? arguments)
    {
        if (arguments is null || arguments.Count == 0)
        {
            return null;
        }
        if (arguments.Count > MaxArgumentCount)
        {
            throw new DomainException($"MCP 启动参数不能超过 {MaxArgumentCount} 项");
        }
        foreach (var argument in arguments)
        {
            if (argument is null || argument.Length > MaxArgumentLength)
            {
                throw new DomainException($"单条 MCP 启动参数不能超过 {MaxArgumentLength} 个字符");
            }
        }
        var json = JsonSerializer.Serialize(arguments, JsonOptions);
        if (json.Length > MaxArgumentsJsonLength)
        {
            throw new DomainException($"MCP 启动参数序列化正文不能超过 {MaxArgumentsJsonLength} 个字符");
        }
        return json;
    }

    /// <summary>解析启动参数；非法 JSON 直接拒绝。</summary>
    public static IReadOnlyList<string> ParseArguments(string? argumentsJson)
    {
        if (string.IsNullOrWhiteSpace(argumentsJson))
        {
            return [];
        }
        try
        {
            var parsed = JsonSerializer.Deserialize<string[]>(argumentsJson, JsonOptions);
            return parsed ?? [];
        }
        catch (JsonException)
        {
            throw new DomainException("MCP 启动参数 JSON 格式不合法");
        }
    }

    /// <summary>
    /// 启用工具归一：null/空集合落为 null（语义为“全量”）；非空按去重、排序后的确定性 JSON 持久化。
    /// </summary>
    public static string? SerializeEnabledTools(IReadOnlyList<string>? enabledTools)
    {
        if (enabledTools is null || enabledTools.Count == 0)
        {
            return null;
        }
        if (enabledTools.Count > MaxEnabledToolCount)
        {
            throw new DomainException($"MCP 启用工具不能超过 {MaxEnabledToolCount} 项");
        }

        var normalized = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var tool in enabledTools)
        {
            if (string.IsNullOrWhiteSpace(tool))
            {
                throw new DomainException("MCP 启用工具名不能为空");
            }
            var value = tool.Trim();
            if (value.Length > MaxEnabledToolNameLength)
            {
                throw new DomainException($"MCP 启用工具名不能超过 {MaxEnabledToolNameLength} 个字符");
            }
            normalized.Add(value);
        }

        var json = JsonSerializer.Serialize(normalized, JsonOptions);
        if (json.Length > MaxEnabledToolsJsonLength)
        {
            throw new DomainException($"MCP 启用工具序列化正文不能超过 {MaxEnabledToolsJsonLength} 个字符");
        }
        return json;
    }

    /// <summary>解析启用工具；空/非法 JSON 分别回落“全量”与显式报错。</summary>
    public static IReadOnlyList<string> ParseEnabledTools(string? enabledToolsJson)
    {
        if (string.IsNullOrWhiteSpace(enabledToolsJson))
        {
            return [];
        }
        try
        {
            var parsed = JsonSerializer.Deserialize<string[]>(enabledToolsJson, JsonOptions);
            return parsed ?? [];
        }
        catch (JsonException)
        {
            throw new DomainException("MCP 启用工具 JSON 格式不合法");
        }
    }

    /// <summary>环境变量归一：null/空集合落为 null，非空按确定性 JSON 对象加密持久化。</summary>
    public static string? NormalizeEnvironment(IReadOnlyDictionary<string, string>? environment)
    {
        if (environment is null || environment.Count == 0)
        {
            return null;
        }
        if (environment.Count > MaxEnvironmentCount)
        {
            throw new DomainException($"MCP 环境变量不能超过 {MaxEnvironmentCount} 项");
        }
        var normalized = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in environment)
        {
            if (string.IsNullOrWhiteSpace(key) || !IsValidEnvironmentName(key))
            {
                throw new DomainException("MCP 环境变量名称格式不合法");
            }
            if (value is null || value.Length > MaxHeaderValueLength)
            {
                throw new DomainException($"MCP 环境变量值不能超过 {MaxHeaderValueLength} 个字符");
            }
            ValidateHeaderValue(value);
            normalized[key] = value;
        }
        var json = JsonSerializer.Serialize(normalized, JsonOptions);
        if (json.Length > MaxEnvironmentJsonLength)
        {
            throw new DomainException($"MCP 环境变量序列化正文不能超过 {MaxEnvironmentJsonLength} 个字符");
        }
        return json;
    }

    /// <summary>解析环境变量；非法 JSON 直接拒绝。</summary>
    public static IReadOnlyDictionary<string, string> ParseEnvironment(string? environmentJson)
    {
        if (string.IsNullOrWhiteSpace(environmentJson))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(environmentJson, JsonOptions)
                   ?? new Dictionary<string, string>(StringComparer.Ordinal);
        }
        catch (JsonException)
        {
            throw new DomainException("MCP 环境变量 JSON 格式不合法");
        }
    }

    /// <summary>只返回环境变量名称（响应绝不回值）。</summary>
    public static IReadOnlyList<string> ParseEnvironmentNames(string? environmentJson)
        => ParseEnvironment(environmentJson).Keys.OrderBy(key => key, StringComparer.Ordinal).ToArray();

    private static bool IsValidEnvironmentName(string name)
        => name.Length <= 200
           && (char.IsAsciiLetter(name[0]) || name[0] == '_')
           && name.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');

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

        var json = JsonSerializer.Serialize(normalized, JsonOptions);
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
