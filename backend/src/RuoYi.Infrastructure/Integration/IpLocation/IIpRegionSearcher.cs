namespace RuoYi.Infrastructure.Integration.IpLocation;

/// <summary>
/// ip2region 查询接缝（对应源 Ip2Region.search）：隔离第三方库，便于单测注入假实现。
/// 查询失败返回 null，由上层统一降级为"未知"。
/// </summary>
public interface IIpRegionSearcher
{
    /// <summary>查询 IP 归属地（形如 "中国|0|广东省|深圳市|电信"）；未命中返回 null</summary>
    string? Search(string ip);
}