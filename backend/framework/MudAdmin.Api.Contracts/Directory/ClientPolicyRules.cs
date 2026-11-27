namespace MudAdmin.Api.Contracts.Directory;

/// <summary>客户端 IP 与访问路径规则匹配，供认证用例和表示层中间件共用。</summary>
public static class ClientPolicyRules
{
    public static bool MatchAnyPath(IReadOnlyList<string> rules, string path)
    {
        if (rules.Count == 0)
        {
            return true;
        }

        var value = string.IsNullOrEmpty(path) ? "/" : path;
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

    public static bool MatchAnyIp(IReadOnlyList<string> rules, string? ip)
    {
        if (rules.Count == 0)
        {
            return true;
        }

        var value = ip ?? string.Empty;
        var addressBytes = System.Net.IPAddress.TryParse(value, out var address) ? address.GetAddressBytes() : null;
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
                && System.Net.IPAddress.TryParse(normalized.AsSpan(0, slash), out var network)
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
                if (value.StartsWith(normalized.AsSpan(0, normalized.Length - 1), StringComparison.Ordinal))
                {
                    return true;
                }
            }
            else if (string.Equals(normalized, value, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    public static bool MatchIp(string rule, string? ip)
        => !string.IsNullOrWhiteSpace(rule) && MatchAnyIp([rule.Trim()], ip);

    private static bool InNetwork(System.Net.IPAddress network, int prefixLength, byte[] addressBytes)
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
