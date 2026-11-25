using System.Net.Http;
using System.Net.Http.Headers;

namespace MudAdmin.Modules.Workflow.Application.Integration;

/// <summary>自动化与连接器共用的出站 HTTP Header、地址安全规则。</summary>
public static class WorkflowOutboundHttpPolicy
{
    /// <summary>Header 名称最大长度。</summary>
    public const int MaxHeaderNameLength = 64;

    /// <summary>Header 值最大长度。</summary>
    public const int MaxHeaderValueLength = 8192;

    private const string ContentTypeHeader = "Content-Type";

    /// <summary>可直接配置的标准安全 Header；业务扩展头仅允许 X- 前缀。</summary>
    private static readonly HashSet<string> AllowedHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Accept", "Accept-Encoding", "Accept-Language", "Cache-Control", ContentTypeHeader,
        "Idempotency-Key", "Origin", "Pragma", "Prefer", "User-Agent"
    };

    /// <summary>即使位于 X- 前缀内，也不得由调用方配置的代理/路由敏感头。</summary>
    private static readonly HashSet<string> BlockedHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Authorization", "Proxy-Authorization", "Host", "Content-Length", "Transfer-Encoding",
        "Connection", "Cookie", "Upgrade", "TE", "Trailer", "Forwarded", "X-Forwarded",
        "X-Real-IP", "X-Client-IP", "X-Remote-IP", "X-Remote-Addr", "X-Originating-IP",
        "X-Original-URL", "X-Original-Uri", "X-Rewrite-URL", "X-HTTP-Method-Override",
        "X-Method-Override", "X-Original-Method"
    };

    /// <summary>校验 Header 名称和值；保存期与变量替换后的运行期必须同时调用。</summary>
    public static string? ValidateHeader(string? name, string? value)
    {
        var headerName = name?.Trim() ?? string.Empty;
        if (headerName.Length is 0 or > MaxHeaderNameLength || !headerName.All(IsTokenCharacter))
        {
            return $"Header 名称[{headerName}]不合法";
        }
        if (!IsAllowedHeaderName(headerName))
        {
            return $"Header[{headerName}]不允许自定义（不在安全白名单）";
        }

        return ValidateHeaderValue(headerName, value);
    }

    /// <summary>仅校验 Header 值；供程序内置且名称可信的凭据头使用。</summary>
    public static string? ValidateHeaderValue(string name, string? value)
    {
        var headerValue = value ?? string.Empty;
        if (headerValue.Length > MaxHeaderValueLength)
        {
            return $"Header[{name}]的值长度不能超过 {MaxHeaderValueLength}";
        }
        foreach (var character in headerValue)
        {
            if (character is '\r' or '\n' || (char.IsControl(character) && character != '\t'))
            {
                return $"Header[{name}]的值不允许包含控制字符或换行";
            }
        }
        if (string.Equals(name, ContentTypeHeader, StringComparison.OrdinalIgnoreCase)
            && !MediaTypeHeaderValue.TryParse(headerValue, out _))
        {
            return $"Header[{name}]的值不是合法的 Content-Type";
        }
        return null;
    }

    /// <summary>校验程序内置 Header 的值，失败即抛领域异常。</summary>
    public static void EnsureHeaderValue(string name, string? value)
    {
        var error = ValidateHeaderValue(name, value);
        if (error is not null)
        {
            throw new DomainException(error);
        }
    }

    /// <summary>校验失败即抛领域异常。</summary>
    public static void EnsureHeader(string? name, string? value)
    {
        var error = ValidateHeader(name, value);
        if (error is not null)
        {
            throw new DomainException(error);
        }
    }

    /// <summary>把已校验的 Header 加到请求的正确集合；Content-Type 属于内容头而非普通请求头。</summary>
    public static bool TryAddHeader(HttpRequestMessage request, string name, string value)
    {
        if (string.Equals(name, ContentTypeHeader, StringComparison.OrdinalIgnoreCase))
        {
            request.Content ??= new ByteArrayContent([]);
            request.Content.Headers.Remove(name);
            return request.Content.Headers.TryAddWithoutValidation(name, value);
        }
        return request.Headers.TryAddWithoutValidation(name, value);
    }

    /// <summary>拒绝 URL 中的用户信息，避免凭据进入请求 URI 和日志。</summary>
    public static void EnsureNoUserInfo(Uri uri)
    {
        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new DomainException("出站 HTTP 地址不允许携带用户信息");
        }
    }

    private static bool IsAllowedHeaderName(string name)
    {
        if (BlockedHeaders.Contains(name) || name.StartsWith("X-Forwarded-", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        return AllowedHeaders.Contains(name)
               || name.StartsWith("X-", StringComparison.OrdinalIgnoreCase)
               || name.StartsWith("If-", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsTokenCharacter(char character)
        => char.IsAsciiLetterOrDigit(character) || "!#$%&'*+-.^_`|~".Contains(character);
}
