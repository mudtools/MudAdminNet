namespace MudAdmin.Api.Context;

/// <summary>
/// 从 HttpContext 解析客户端信息的实现（表示层）。
/// 无 HTTP 上下文（后台任务/单测）时返回 null，调用方据此写空字段。
/// </summary>
public sealed class HttpClientInfoAccessor(IHttpContextAccessor accessor) : IClientInfo
{
    public string? Ip
    {
        get
        {
            var connection = accessor.HttpContext?.Connection;
            // 真实客户端 IP 唯一来源是 Connection.RemoteIpAddress：
            // 反向代理场景由 ForwardedHeaders 中间件（Web:KnownProxies）在管道最前还原，
            // 业务代码禁止手动解析 X-Forwarded-For（客户端可伪造，auth-security-remediation-plan P0）。
            return connection?.RemoteIpAddress?.ToString();
        }
    }

    public string? Browser => ParseBrowser(UserAgent);

    public string? Os => ParseOs(UserAgent);

    public string? RequestPath => accessor.HttpContext?.Request.Path.Value;

    public string? ClientId
    {
        get
        {
            var value = accessor.HttpContext?.Request.Headers["ClientID"].ToString();
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }
    }

    private string? UserAgent => accessor.HttpContext?.Request.Headers.UserAgent.ToString();

    internal static string? ParseBrowser(string? userAgent)
    {
        if (string.IsNullOrEmpty(userAgent))
        {
            return null;
        }
        // 顺序敏感：Edge/Chrome 的 UA 都含 Safari，需先判具体内核
        if (userAgent.Contains("Edg/", StringComparison.Ordinal))
        {
            return "Edge";
        }
        if (userAgent.Contains("OPR/", StringComparison.Ordinal) || userAgent.Contains("Opera", StringComparison.Ordinal))
        {
            return "Opera";
        }
        if (userAgent.Contains("Firefox/", StringComparison.Ordinal))
        {
            return "Firefox";
        }
        if (userAgent.Contains("Chrome/", StringComparison.Ordinal))
        {
            return "Chrome";
        }
        if (userAgent.Contains("Safari/", StringComparison.Ordinal))
        {
            return "Safari";
        }
        // 非浏览器客户端（curl/HttpClient/Postman）原样截断，保留可诊断信息
        return userAgent.Length > 64 ? userAgent[..64] : userAgent;
    }

    internal static string? ParseOs(string? userAgent)
    {
        if (string.IsNullOrEmpty(userAgent))
        {
            return null;
        }
        if (userAgent.Contains("Windows", StringComparison.Ordinal))
        {
            return "Windows";
        }
        if (userAgent.Contains("Android", StringComparison.Ordinal))
        {
            return "Android";
        }
        if (userAgent.Contains("iPhone", StringComparison.Ordinal) || userAgent.Contains("iPad", StringComparison.Ordinal))
        {
            return "iOS";
        }
        if (userAgent.Contains("Mac OS X", StringComparison.Ordinal))
        {
            return "macOS";
        }
        if (userAgent.Contains("Linux", StringComparison.Ordinal))
        {
            return "Linux";
        }
        return "Unknown";
    }
}
