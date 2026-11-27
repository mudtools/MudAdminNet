using MudAdmin.Api.Contracts.Directory;

namespace MudAdmin.Api.Middleware;

/// <summary>客户端策略匹配的表示层入口，规则实现由 Contracts 供匿名认证用例共用。</summary>
public static class ClientPolicyMatcher
{
    public static bool MatchAnyPath(IReadOnlyList<string> rules, PathString path)
        => ClientPolicyRules.MatchAnyPath(rules, path.HasValue ? path.Value! : "/");

    public static bool MatchPath(string rule, string path)
        => ClientPolicyRules.MatchPath(rule, path);

    public static bool MatchAnyIp(IReadOnlyList<string> rules, string ip)
        => ClientPolicyRules.MatchAnyIp(rules, ip);

    public static bool MatchIp(string rule, string ip)
        => ClientPolicyRules.MatchIp(rule, ip);
}
