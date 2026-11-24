using System.Net;
using System.Net.Sockets;

using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.SharedKernel.Security;

/// <summary>
/// 出站地址校验（防 SSRF）：拒绝回环/私网/链路本地地址，域名先解析再逐个地址校验。
/// 自动化 HTTP、连接器与表单远程数据源共用，避免各写一份判定漂移。
/// </summary>
public static class PublicAddressGuard
{
    /// <summary>校验地址是否为可访问的公网地址；<paramref name="purpose"/> 用于错误文案前缀（如「自动化 HTTP 」）</summary>
    public static async Task EnsurePublicAsync(Uri uri, string purpose, CancellationToken ct = default)
    {
        if (uri.IsLoopback || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainException($"{purpose}地址禁止访问本机：{uri.Host}");
        }

        if (IPAddress.TryParse(uri.Host, out var literal))
        {
            EnsurePublic(uri.Host, literal, purpose);
            return;
        }

        IPAddress[] addresses;
        try
        {
            addresses = await Dns.GetHostAddressesAsync(uri.Host, ct);
        }
        catch (SocketException)
        {
            throw new DomainException($"{purpose}地址无法解析：{uri.Host}");
        }

        foreach (var address in addresses)
        {
            EnsurePublic(uri.Host, address, purpose);
        }
    }

    /// <summary>私网/回环/链路本地地址判定（IPv4 私网段 + IPv6 链路本地与 fc00::/7）</summary>
    public static bool IsPrivate(IPAddress address)
    {
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv6LinkLocal || address.IsIPv6SiteLocal)
            {
                return true;
            }
            var bytes = address.GetAddressBytes();
            // fc00::/7 唯一本地地址
            return (bytes[0] & 0xFE) == 0xFC;
        }

        var parts = address.GetAddressBytes();
        return parts[0] switch
        {
            10 => true,
            127 => true,
            169 when parts[1] == 254 => true,
            172 when parts[1] is >= 16 and <= 31 => true,
            192 when parts[1] == 168 => true,
            _ => false
        };
    }

    private static void EnsurePublic(string host, IPAddress address, string purpose)
    {
        if (IPAddress.IsLoopback(address) || IsPrivate(address))
        {
            throw new DomainException($"{purpose}地址禁止访问内网：{host}");
        }
    }
}
