using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace RuoYi.Infrastructure.Integration.IpLocation;

/// <summary>
/// IP 归属地解析（对应源 AddressUtils.getRealAddressByIP + RegionUtils.getRegion）：
/// ① 清洗 HTML 标签（源 HtmlUtil.cleanHtmlTag）；
/// ② 非 IPv4/IPv6 → "XX XX"；
/// ③ 内网/环回/链路本地/共享地址 → "内网IP"（不查库）；
/// ④ 公网查 xdb，命中结果中的 "0" 占位替换为"未知"，空结果/异常 → "未知"。
/// </summary>
public sealed partial class IpLocationService(
    IIpRegionSearcher searcher,
    IOptions<IpLocationOptions> options,
    ILogger<IpLocationService> logger) : IIpLocationService
{
    private readonly IpLocationOptions _options = options.Value;

    public string Resolve(string? ip)
    {
        var cleaned = Clean(ip);
        if (string.IsNullOrEmpty(cleaned))
        {
            return _options.UnknownIp;
        }

        if (!IPAddress.TryParse(cleaned, out var address))
        {
            return _options.UnknownIp;
        }

        // IPv4 映射地址按 IPv4 处理（源 InetAddress.getByName 归一）
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IsInnerAddress(address))
        {
            return _options.LocalAddress;
        }

        return Search(cleaned);
    }

    private string Search(string ip)
    {
        if (!_options.Enabled)
        {
            return _options.UnknownAddress;
        }

        try
        {
            var region = searcher.Search(ip);
            if (string.IsNullOrWhiteSpace(region))
            {
                return _options.UnknownAddress;
            }

            // 源端语义：地址库中的 "0" 是未知占位，逐段替换
            return region.Replace("0", _options.UnknownAddress, StringComparison.Ordinal);
        }
        catch (Exception ex)
        {
            Log.LogError1(logger, ex, ip);
            return _options.UnknownAddress;
        }
    }

    /// <summary>清洗 HTML 标签并去空白（源 HtmlUtil.cleanHtmlTag + blankToDefault）</summary>
    private static string Clean(string? ip)
        => string.IsNullOrWhiteSpace(ip) ? string.Empty : HtmlTagRegex().Replace(ip, string.Empty).Trim();

    /// <summary>
    /// 内网判定（对齐源 NetUtil.isInnerIP / NetUtil.isInnerIPv6）：
    /// IPv4 10/8、172.16/12、192.168/16、127/8、169.254/16、100.64/10；
    /// IPv6 通配符、环回、链路本地（fe80::/10）、站点本地（fec0::/10）。
    /// </summary>
    private static bool IsInnerAddress(IPAddress address)
    {
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return b[0] == 10
                   || (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
                   || (b[0] == 192 && b[1] == 168)
                   || b[0] == 127
                   || (b[0] == 169 && b[1] == 254)
                   || (b[0] == 100 && b[1] >= 64 && b[1] <= 127);
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return address.Equals(IPAddress.IPv6Any)
                   || IPAddress.IsLoopback(address)
                   || address.IsIPv6LinkLocal
                   || address.IsIPv6SiteLocal;
        }

        return false;
    }

    [GeneratedRegex("<[^>]*>", RegexOptions.CultureInvariant)]
    private static partial Regex HtmlTagRegex();

    /// <summary>本类型日志定义（[LoggerMessage] 源生成，零分配、编译期校验模板与参数）。</summary>
    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Error, Message = "IP 地址离线解析失败：{Ip}")]
        public static partial void LogError1(ILogger logger, Exception exception, string ip);

    }
}