using System.Net;
using System.Net.Http;
using System.Net.Sockets;

using MudAdmin.SharedKernel.Exceptions;

namespace MudAdmin.SharedKernel.Security;

/// <summary>
/// 出站地址校验（防 SSRF）：只允许全球单播公网地址，并可在连接层固定本次校验通过的 IP。
/// 域名必须在预校验与实际连接时分别解析；连接回调保留原始 Host 与 TLS SNI，避免 DNS 重绑定。
/// </summary>
public static class PublicAddressGuard
{
    /// <summary>校验地址是否为可访问的公网地址；<paramref name="purpose"/> 用于错误文案前缀。</summary>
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

        var addresses = await ResolveAsync(uri.Host, purpose, ct);
        EnsureAllPublic(uri.Host, addresses, purpose);
    }

    /// <summary>
    /// 创建统一出站 Handler：禁用代理、重定向与 Cookie，并在连接层固定本次校验通过的 IP。
    /// HTTPS 的 SNI 与证书主机名校验仍由 <see cref="SocketsHttpHandler"/> 按原始请求 Host 完成。
    /// </summary>
    public static SocketsHttpHandler CreateHandler(string purpose)
        => new()
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            ConnectCallback = CreateConnectCallback(purpose)
        };

    /// <summary>
    /// 创建固定 IP 的 TCP 连接回调：连接前重新解析并校验全部地址，只连接已验证地址；
    /// 返回原始网络流，避免在 Handler 的 HTTPS TLS 之外再重复封装一层 TLS。
    /// </summary>
    public static Func<SocketsHttpConnectionContext, CancellationToken, ValueTask<Stream>> CreateConnectCallback(string purpose)
        => async (context, cancellationToken) =>
        {
            var endpoint = context.DnsEndPoint;
            var addresses = await ResolveAsync(endpoint.Host, purpose, cancellationToken);
            // 必须先审完 DNS 返回的每一个地址，再尝试连接；不能因首个公网地址可连而跳过后续私网地址。
            EnsureAllPublic(endpoint.Host, addresses, purpose);
            Exception? lastError = null;
            foreach (var address in addresses)
            {
                var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
                {
                    NoDelay = true
                };
                try
                {
                    await socket.ConnectAsync(new IPEndPoint(address, endpoint.Port), cancellationToken);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch (OperationCanceledException)
                {
                    socket.Dispose();
                    throw;
                }
                catch (Exception ex)
                {
                    socket.Dispose();
                    lastError = ex;
                }
            }

            throw new HttpRequestException($"{purpose}地址连接失败：{endpoint.Host}", lastError);
        };

    /// <summary>校验 DNS 返回的全部地址；任一非公网地址即拒绝，供预检与连接回调共同使用。</summary>
    public static void EnsureAllPublic(string host, IEnumerable<IPAddress> addresses, string purpose)
    {
        foreach (var address in addresses)
        {
            EnsurePublic(host, address, purpose);
        }
    }

    /// <summary>是否为不可公网访问的地址（含保留、文档、NAT64 与 IPv4-mapped IPv6 等）。</summary>
    public static bool IsPrivate(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any)
            || IPAddress.IsLoopback(address) || address.IsIPv6LinkLocal || address.IsIPv6SiteLocal
            || address.IsIPv6Multicast || address.IsIPv6Teredo)
        {
            return true;
        }

        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            // fc00::/7 唯一本地地址；特殊过渡/文档段不视为可出网公网地址。
            return (bytes[0] & 0xFE) == 0xFC
                || bytes[0] == 0x20 && bytes[1] == 0x02 // 6to4
                || bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x00 && bytes[3] == 0x02 // 2001:2::/48 基准测试
                || bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x00 && bytes[3] == 0x10
                   && (bytes[4] & 0xF0) == 0 // ORCHID（2001:10::/28）
                || bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x00 && bytes[3] == 0x20
                   && (bytes[4] & 0xF0) == 0 // ORCHIDv2（2001:20::/28）
                || bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x0D && bytes[3] == 0xB8 // 2001:db8::/32
                || bytes[0] == 0x00 && bytes[1] == 0x64 && bytes[2] == 0xFF && bytes[3] == 0x9B // NAT64 well-known
                || bytes[0] == 0x00 && bytes[1] == 0x64 && bytes[2] == 0xFF && bytes[3] == 0x9B
                   && bytes[4] == 0x00 && bytes[5] == 0x01 // 64:ff9b:1::/48 本地 NAT64
                || bytes[0] == 0x01 && bytes[1] == 0x00 && bytes[2] == 0x00 && bytes[3] == 0x00
                   && bytes[4] == 0x00 && bytes[5] == 0x00 && bytes[6] == 0x00 && bytes[7] == 0x00 // 100::/64 discard-only
                || bytes[0] == 0x3F && bytes[1] == 0xFF && (bytes[2] & 0xF0) == 0 // 3fff::/20 文档段
                || bytes[0] == 0x5F && bytes[1] == 0x00 // 5f00::/16 SRL 保留段
                || bytes.Take(12).All(value => value == 0); // IPv4-compatible/未指定地址
        }

        var a = bytes[0];
        var b = bytes[1];
        return a switch
        {
            0 or 10 or 127 => true,
            >= 224 => true,
            100 when b is >= 64 and <= 127 => true, // CGNAT
            169 when b == 254 => true,
            172 when b is >= 16 and <= 31 => true,
            192 when b == 0 => true, // IETF 协议分配与保留段
            192 when b == 88 && bytes[2] == 99 => true, // 6to4 中继弃用段
            192 when b == 168 => true,
            198 when b is 18 or 19 => true, // 基准测试
            198 when b == 51 && bytes[2] == 100 => true, // 文档段
            203 when b == 0 && bytes[2] == 113 => true, // 文档段
            _ => false
        };
    }

    private static async Task<IPAddress[]> ResolveAsync(string host, string purpose, CancellationToken ct)
    {
        if (IPAddress.TryParse(host, out var literal))
        {
            _ = literal;
            return [literal];
        }

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, ct);
            if (addresses.Length == 0)
            {
                throw new DomainException($"{purpose}地址无法解析：{host}");
            }
            return addresses;
        }
        catch (SocketException)
        {
            throw new DomainException($"{purpose}地址无法解析：{host}");
        }
    }

    private static void EnsurePublic(string host, IPAddress address, string purpose)
    {
        if (IPAddress.IsLoopback(address) || IsPrivate(address))
        {
            throw new DomainException($"{purpose}地址禁止访问内网或保留地址：{host}");
        }
    }
}
