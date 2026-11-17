using RuoYi.Api.Contracts.Context;

namespace RuoYi.Api.Context;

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
            if (connection?.RemoteIpAddress is null)
            {
                return null;
            }
            // 反向代理场景：优先 X-Forwarded-For 首个地址
            var forwarded = accessor.HttpContext!.Request.Headers["X-Forwarded-For"].ToString();
            if (!string.IsNullOrEmpty(forwarded))
            {
                var first = forwarded.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                    .FirstOrDefault();
                if (!string.IsNullOrEmpty(first))
                {
                    return first;
                }
            }
            return connection.RemoteIpAddress.ToString();
        }
    }

    public string? Browser => ParseBrowser(UserAgent);

    public string? Os => ParseOs(UserAgent);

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
