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
        foreach (var rule in rules)
        {
            if (MatchPath(rule, value))
            {
                return true;
            }
        }

        return false;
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

        // `/**` 与末尾 `/*` 保留源端递归前缀语义。
        if (rule.EndsWith("/**", StringComparison.Ordinal))
        {
            var prefixLength = rule.Length - 3;
            return path.AsSpan().StartsWith(rule.AsSpan(0, prefixLength), StringComparison.OrdinalIgnoreCase)
                   && (path.Length == prefixLength || path[prefixLength] == '/');
        }

        if (rule.EndsWith("/*", StringComparison.Ordinal)
            && rule.IndexOf('*') == rule.Length - 1)
        {
            return path.StartsWith(rule.AsSpan(0, rule.Length - 1), StringComparison.OrdinalIgnoreCase);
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

        var addressBytes = IPAddress.TryParse(ip, out var address) ? address.GetAddressBytes() : null;
        foreach (var rule in rules)
        {
            if (string.IsNullOrWhiteSpace(rule))
            {
                continue;
            }

            var normalized = rule.Trim();
            if (normalized is "*" or "0.0.0.0/0")
            {
                return true;
            }

            var slash = normalized.IndexOf('/');
            if (slash > 0 && addressBytes is not null
                && IPAddress.TryParse(normalized.AsSpan(0, slash), out var network)
                && int.TryParse(normalized.AsSpan(slash + 1), out var prefixLength))
            {
                if (InNetwork(network, prefixLength, addressBytes))
                {
                    return true;
                }

                continue;
            }

            if (normalized.EndsWith('*'))
            {
                if (ip.StartsWith(normalized.AsSpan(0, normalized.Length - 1), StringComparison.Ordinal))
                {
                    return true;
                }
            }
            else if (string.Equals(normalized, ip, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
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
            return InNetwork(network, prefixLength, address.GetAddressBytes());
        }

        // 前缀通配：192.168.* / 10.0.0.*
        if (rule.EndsWith('*'))
        {
            return ip.StartsWith(rule[..^1], StringComparison.Ordinal);
        }

        return string.Equals(rule, ip, StringComparison.OrdinalIgnoreCase);
    }

    private static bool InNetwork(IPAddress network, int prefixLength, byte[] addressBytes)
    {
        var networkBytes = network.GetAddressBytes();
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

    /// <summary>通配匹配（* 不跨越路径分隔符），避免每请求编译正则</summary>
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

            if (starIndex >= 0 && matchIndex < value.Length && value[matchIndex] != '/')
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
