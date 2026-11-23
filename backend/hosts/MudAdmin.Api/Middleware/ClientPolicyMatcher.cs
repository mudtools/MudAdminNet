using System.Net;

namespace MudAdmin.Api.Middleware;

/// <summary>
/// 客户端策略匹配（对应源 SysClientServiceImpl 的 access_path / ip_whitelist 语义）：
/// 路径支持 <c>/**</c>、<c>/*</c> 与单段 <c>*</c> 通配；IP 支持精确、<c>192.168.*</c> 前缀通配与 CIDR。
/// 纯函数、无状态，便于单测。
/// </summary>
public static class ClientPolicyMatcher
{
    /// <summary>路径是否命中任一规则（规则为空视为不限制）</summary>
    public static bool MatchAnyPath(IReadOnlyList<string> rules, PathString path)
    {
        if (rules.Count == 0)
        {
            return true;
        }

        var value = path.HasValue ? path.Value! : "/";
        return rules.Any(rule => MatchPath(rule, value));
    }

    public static bool MatchPath(string rule, string path)
    {
        if (string.IsNullOrEmpty(rule))
        {
            return false;
        }

        if (rule is "*" or "/**")
        {
            return true;
        }

        if (!rule.Contains('*', StringComparison.Ordinal))
        {
            return string.Equals(rule, path, StringComparison.OrdinalIgnoreCase);
        }

        // `/**` 与 `/*` 按前缀匹配（源 normalizeAccessPath 把 `*` 归一为 `/**`）
        if (rule.EndsWith("/**", StringComparison.Ordinal))
        {
            var prefix = rule[..^3];
            return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                   && (path.Length == prefix.Length
                       || path[prefix.Length] == '/');
        }

        if (rule.EndsWith('*'))
        {
            var prefix = rule[..^1];
            return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        return MatchWildcard(rule, path);
    }

    /// <summary>IP 是否命中任一白名单规则（规则为空视为不限制）</summary>
    public static bool MatchAnyIp(IReadOnlyList<string> rules, string ip)
    {
        if (rules.Count == 0)
        {
            return true;
        }

        return rules.Any(rule => MatchIp(rule, ip));
    }

    public static bool MatchIp(string rule, string ip)
    {
        if (string.IsNullOrWhiteSpace(rule))
        {
            return false;
        }

        rule = rule.Trim();
        if (rule is "*" or "0.0.0.0/0")
        {
            return true;
        }

        // CIDR
        var slash = rule.IndexOf('/');
        if (slash > 0 && IPAddress.TryParse(rule[..slash], out var network)
                      && int.TryParse(rule[(slash + 1)..], out var prefixLength)
                      && IPAddress.TryParse(ip, out var address))
        {
            return InNetwork(network, prefixLength, address);
        }

        // 前缀通配：192.168.* / 10.0.0.*
        if (rule.EndsWith('*'))
        {
            return ip.StartsWith(rule[..^1], StringComparison.Ordinal);
        }

        return string.Equals(rule, ip, StringComparison.OrdinalIgnoreCase);
    }

    private static bool InNetwork(IPAddress network, int prefixLength, IPAddress address)
    {
        var networkBytes = network.GetAddressBytes();
        var addressBytes = address.GetAddressBytes();
        if (networkBytes.Length != addressBytes.Length)
        {
            return false;
        }

        var maxPrefix = networkBytes.Length * 8;
        if (prefixLength < 0 || prefixLength > maxPrefix)
        {
            return false;
        }

        var fullBytes = prefixLength / 8;
        for (var i = 0; i < fullBytes; i++)
        {
            if (networkBytes[i] != addressBytes[i])
            {
                return false;
            }
        }

        var remainingBits = prefixLength % 8;
        if (remainingBits == 0)
        {
            return true;
        }

        var mask = (byte)(0xFF << (8 - remainingBits));
        return (networkBytes[fullBytes] & mask) == (addressBytes[fullBytes] & mask);
    }

    /// <summary>单段通配（* 匹配任意字符序列），避免每请求编译正则</summary>
    private static bool MatchWildcard(string pattern, string value)
    {
        var p = 0;
        var v = 0;
        var starIndex = -1;
        var matchIndex = 0;

        while (v < value.Length)
        {
            if (p < pattern.Length && (pattern[p] == '*' || char.ToUpperInvariant(pattern[p]) == char.ToUpperInvariant(value[v])))
            {
                if (pattern[p] == '*')
                {
                    starIndex = p;
                    matchIndex = v;
                    p++;
                    continue;
                }
                p++;
                v++;
                continue;
            }

            if (starIndex >= 0)
            {
                p = starIndex + 1;
                matchIndex++;
                v = matchIndex;
                continue;
            }

            return false;
        }

        while (p < pattern.Length && pattern[p] == '*')
        {
            p++;
        }

        return p == pattern.Length;
    }
}
