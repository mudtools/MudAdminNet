namespace RuoYi.Infrastructure.Integration.IpLocation;

/// <summary>
/// IP 归属地解析端口（对应源 AddressUtils.getRealAddressByIP）：
/// 内网 / 非法 IP 直接分类，公网地址查 ip2region 离线库；任何异常降级为"未知"，绝不向上抛出。
/// 登录用户装配（LoginUser.Ipaddr/LoginLocation）与登录/操作日志落库共用本端口。
/// </summary>
public interface IIpLocationService
{
    /// <summary>解析 IP 归属地；IP 为空/非法返回 "XX XX"，内网返回 "内网IP"，查询失败返回 "未知"</summary>
    string Resolve(string? ip);
}