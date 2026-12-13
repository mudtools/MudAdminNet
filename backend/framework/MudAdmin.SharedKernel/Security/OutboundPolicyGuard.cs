using MudAdmin.SharedKernel.Exceptions;
using MudAdmin.SharedKernel.Options;

namespace MudAdmin.SharedKernel.Security;

/// <summary>
/// 出站策略执行点（唯一实现）：把 <see cref="OutboundMode"/> 三态语义与"公网地址校验"合并成一处判定，
/// 工作流连接器、表单远程数据源、AI 远程文件解析三处调用点不再各写一份白名单匹配。
/// <para>
/// 白名单匹配语义（三处统一）：<c>*.example.com</c> 匹配任意子域，其余按主机名精确匹配；
/// 不再保留"裸域名自动包含子域"的隐式规则（要匹配子域请显式写 <c>*.example.com</c>）。
/// </para>
/// </summary>
public static class OutboundPolicyGuard
{
    /// <summary>
    /// 只做策略判定（模式 + 白名单），不做 DNS 解析与公网校验；供"保存期校验/URL 组装期校验"这类同步路径复用。
    /// 违规抛 <see cref="DomainException"/>，文案包含 <paramref name="purpose"/> 便于定位调用点。
    /// </summary>
    public static void EnsureHostAllowed(Uri uri, OutboundTargetOptions policy, string purpose)
    {
        ArgumentNullException.ThrowIfNull(uri);
        ArgumentNullException.ThrowIfNull(policy);

        switch (policy.Mode)
        {
            case OutboundMode.Disabled:
                throw new DomainException($"{purpose}出站已禁用（Outbound 策略 Mode=Disabled）");

            case OutboundMode.AllowList:
                if (policy.AllowedHosts is not { Length: > 0 })
                {
                    throw new DomainException(
                        $"{purpose}出站白名单为空：Mode=AllowList 必须在 Outbound:<目标>:AllowedHosts 登记主机");
                }

                if (!policy.AllowedHosts.Any(pattern => HostMatches(uri.Host, pattern)))
                {
                    throw new DomainException($"{purpose}域名[{uri.Host}]不在白名单内");
                }

                break;

            case OutboundMode.PublicOnly:
                break;

            default:
                throw new DomainException($"{purpose}出站模式非法：{policy.Mode}");
        }
    }

    /// <summary>
    /// 完整判定：策略判定 + 公网地址校验（<see cref="PublicAddressGuard"/>，防 SSRF）。
    /// 三处调用点的运行期路径必须走本方法，不要只做白名单匹配。
    /// </summary>
    public static async Task EnsureAllowedAsync(Uri uri, OutboundTargetOptions policy, string purpose,
        CancellationToken ct = default)
    {
        EnsureHostAllowed(uri, policy, purpose);
        await PublicAddressGuard.EnsurePublicAsync(uri, purpose, ct).ConfigureAwait(false);
    }

    /// <summary>主机名与白名单规则匹配（<c>*.example.com</c> = 任意子域；其余精确匹配）。</summary>
    public static bool HostMatches(string host, string pattern)
    {
        var rule = pattern.Trim();
        if (rule.Length == 0)
        {
            return false;
        }

        return rule.StartsWith("*.", StringComparison.Ordinal)
            ? host.EndsWith(rule[1..], StringComparison.OrdinalIgnoreCase)
            : string.Equals(host, rule, StringComparison.OrdinalIgnoreCase);
    }
}
